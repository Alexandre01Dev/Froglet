using System.Diagnostics;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Documents;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Analysis;

/// <summary>The diagnostics produced for one document, grouped by the file they belong to.</summary>
public sealed class AnalysisResult
{
    public AnalysisResult(
        TextDocumentState document,
        IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> diagnosticsByFile,
        SyntaxTree syntaxTree,
        TimeSpan duration,
        IReadOnlyList<FletAppliedSuppression>? appliedSuppressions = null)
    {
        Document = document;
        DiagnosticsByFile = diagnosticsByFile;
        SyntaxTree = syntaxTree;
        Duration = duration;
        AppliedSuppressions = appliedSuppressions ?? Array.Empty<FletAppliedSuppression>();
    }

    /// <summary>The snapshot that was analysed.</summary>
    public TextDocumentState Document { get; }

    /// <summary>
    /// Diagnostics keyed by absolute file path. A single edit can produce diagnostics in an
    /// imported file, and those belong to that file's URI, not to the one being typed in.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> DiagnosticsByFile { get; }

    /// <summary>
    /// The tree, parsed with the project's active syntax set.
    /// </summary>
    /// <remarks>
    /// Present even when compilation failed outright. Every feature from increment 5 onward —
    /// completion, hover, definition, symbols — reads this rather than the compiler's output,
    /// because those features are wanted exactly when the code does not compile.
    /// </remarks>
    public SyntaxTree SyntaxTree { get; }

    /// <summary>How long the analysis took — the number the 50 ms target is measured against.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Valid allow directives that suppressed host-analyzer findings.</summary>
    public IReadOnlyList<FletAppliedSuppression> AppliedSuppressions { get; }
}

/// <summary>
/// Runs the Froglet front-end over a buffer.
/// </summary>
/// <remarks>
/// <para>
/// This class deliberately owns no knowledge of the language. It calls
/// <see cref="FletCompilation"/> exactly as <c>FrogletCli</c> does, which is the whole point
/// of the exercise: the editor and the compiler must never disagree about what is an error,
/// and the only way to guarantee that is to run the same code.
/// </para>
/// <para>
/// Going through <see cref="FletCompilation.Compile"/> rather than parsing directly also gets
/// the project manifest and the active syntax set for free — a project that enables a syntax
/// extension is analysed with that extension, which is the trap the prompt calls out.
/// </para>
/// </remarks>
public sealed class FrogletAnalyzer
{
    private readonly Lock _hostGate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, FletHost> _hostsByProject =
        new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Language.StandardLibraryIndex>
        _librariesByProject = new(StringComparer.Ordinal);
    private readonly Action<FletHostBuilder>? _configureHost;
    private FletHost? _host;
    private Language.StandardLibraryIndex? _library;

    /// <summary>Creates an analyzer with the standard host.</summary>
    public FrogletAnalyzer()
    {
    }

    /// <summary>
    /// Creates an analyzer whose hosts are extended by <paramref name="configureHost"/> — for example to register
    /// source module, generated module, or manifest directive providers, which then apply to every analysis.
    /// </summary>
    public FrogletAnalyzer(Action<FletHostBuilder>? configureHost)
    {
        _configureHost = configureHost;
    }

    private FletHostBuilder Configure(FletHostBuilder builder)
    {
        _configureHost?.Invoke(builder);
        return builder;
    }
    private Engine.EngineAwareness? _engine;

    /// <summary>
    /// The compilation host, built once and reused.
    /// </summary>
    /// <remarks>
    /// Standard library output is discarded: the server compiles but never runs a program, and
    /// a language server that could print to its own stdout would corrupt the protocol stream.
    /// </remarks>
    private FletHost Host
    {
        get
        {
            lock (_hostGate)
            {
                return _host ??= Configure(new FletHostBuilder()
                    .AddStandardLoweringHandlers()
                    .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true))
                    .Build();
            }
        }
    }

    /// <summary>
    /// Builds the standard and workspace-specific hosts before the first document is analysed.
    /// </summary>
    /// <remarks>
    /// Measured on a real Neovim session: without this, the first analysis of a session took
    /// 71 ms — building the standard library host and jitting the compiler — against under
    /// 30 ms for every one after it. Warming up during <c>initialize</c>, while the user is
    /// still opening the file, moves that cost off the typing path entirely.
    /// </remarks>
    public void WarmUp(string? workspacePath = null)
    {
        try
        {
            long start = Stopwatch.GetTimestamp();
            string directory = string.IsNullOrWhiteSpace(workspacePath)
                ? AppContext.BaseDirectory
                : workspacePath;
            string warmupPath = Path.Combine(directory, "__froglet_warmup__.flet");
            const string warmupSource = "print(\"\")\n";
            TextDocumentState warmupDocument = new(
                warmupPath,
                warmupPath,
                "froglet",
                0,
                warmupSource,
                PositionEncoding.Utf16);

            // Run one non-published analysis through the same pipeline as didOpen. This primes
            // the standard library, tooling parser, semantic compiler and engine index together.
            // The path is placed under the initialize root so generated project interfaces are
            // loaded before the first real document needs them.
            _ = Analyze(warmupDocument, CancellationToken.None);

            ServerLog.Debug($"warm-up took {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
        }
        catch (Exception exception)
        {
            // Warming up is an optimisation; failing at it must not stop the server starting.
            ServerLog.Warning($"warm-up failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>
    /// The host's native surface, indexed once for completion and hover.
    /// </summary>
    /// <remarks>
    /// Read from the live host rather than from generated <c>.fleti</c> files on disk, so what
    /// the editor offers is what the compiler will accept — with no generation step in between
    /// that could be out of date.
    /// </remarks>
    public Language.StandardLibraryIndex Library =>
        _library ??= Language.StandardLibraryIndex.Build(Host);

    /// <summary>Knowledge of the Studio project a file belongs to.</summary>
    public Engine.EngineAwareness Engine => _engine ??= new Engine.EngineAwareness(Library);

    /// <summary>
    /// The host to analyse a given file with: the standard library, plus whatever native
    /// declarations the project's generated <c>.fleti</c> files describe.
    /// </summary>
    /// <remarks>
    /// Keyed by the set of interface files rather than by the file being edited, so every
    /// script in a project shares one host and a loose script still gets the plain one.
    /// </remarks>
    public FletHost HostFor(string sourceFilePath)
    {
        IReadOnlyList<string> interfaces = Froglet.LanguageServer.Engine.InterfaceFileReader.Discover(sourceFilePath);
        if (interfaces.Count == 0)
            return Host;

        string key = string.Join('|', interfaces);

        return _hostsByProject.GetOrAdd(key, _ =>
        {
            FletHostBuilder builder = new FletHostBuilder()
                .AddStandardLoweringHandlers()
                .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true);

            foreach (string path in interfaces)
            {
                Froglet.LanguageServer.Engine.InterfaceModule? declarations =
                    Froglet.LanguageServer.Engine.InterfaceFileReader.Read(path);

                // `std` is already registered from the real module; adding it twice would
                // throw, and the real one is better than a transcription of it.
                if (declarations is null || declarations.ModuleName is "std")
                    continue;

                try
                {
                    builder.AddModule(new Froglet.LanguageServer.Engine.InterfaceBackedModule(declarations), exposeGlobally: true);
                    ServerLog.Debug($"registered native module '{declarations.ModuleName}' from {Path.GetFileName(path)}");
                }
                catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
                {
                    // A malformed or duplicated declaration must not stop the server; the file
                    // is simply analysed without that module.
                    ServerLog.Warning($"could not register '{path}': {exception.Message}");
                }
            }

            return Configure(builder).Build();
        });
    }

    /// <summary>The native surface available to a given file, interfaces included.</summary>
    public Language.StandardLibraryIndex LibraryFor(string sourceFilePath)
    {
        FletHost host = HostFor(sourceFilePath);
        return ReferenceEquals(host, _host)
            ? Library
            : _librariesByProject.GetOrAdd(
                sourceFilePath, _ => Language.StandardLibraryIndex.Build(host));
    }

    /// <summary>
    /// Parses a buffer for an editor feature, with no semantic phase.
    /// </summary>
    /// <remarks>
    /// Completion, hover and definition need the tree and nothing else, and they need it on
    /// the buffer as it stands right now rather than on whatever the debounced analysis last
    /// looked at.
    /// </remarks>
    public FletParseResult ParseForFeatures(TextDocumentState document) =>
        FletSyntaxAnalysis.Parse(document.Content, document.FilePath, HostFor(document.FilePath));

    /// <summary>Analyses a buffer and returns every diagnostic it produces.</summary>
    public AnalysisResult Analyze(TextDocumentState document, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        long start = Stopwatch.GetTimestamp();

        // Parse first, and keep the tree whatever happens next. This is the tree the editor
        // features read: it exists for source that does not compile, which is precisely when
        // the user is asking for completion.
        FletHost host = HostFor(document.FilePath);
        FletParseResult parse = FletSyntaxAnalysis.Parse(document.Content, document.FilePath, host);
        IReadOnlyList<Diagnostic> diagnostics = parse.Diagnostics;
        IReadOnlyList<FletAppliedSuppression> appliedSuppressions = parse.AppliedSuppressions;

        // Gated on the *syntax* being sound, not on the parse result being spotless. A project
        // whose manifest cannot be satisfied is still a project whose files deserve analysing:
        // gating on everything meant one bad manifest silenced every diagnostic in every file,
        // and a real Studio project showed a completely blank editor.
        if (parse.SyntaxTree.Diagnostics.Count == 0)
        {
            // Syntax is sound, so the semantic phases can say something useful. Running them
            // on a broken parse would only restate the syntax errors in a worse voice.
            try
            {
                FletCompilationResult result = FletCompilation
                    .Create(document.Content, document.FilePath)
                    .Compile(host);
                appliedSuppressions = result.AppliedSuppressions;

                // The compilation repeats the project diagnostics it already knows about, so
                // union rather than concatenate.
                diagnostics = result.Diagnostics.Count == 0
                    ? parse.ProjectDiagnostics
                    : result.Diagnostics;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A crash in a semantic phase must never take the server down with it: the
                // syntax tree is still good, so the editor keeps working with what it has.
                ServerLog.Warning(
                    $"semantic analysis of {document.FilePath} threw: " +
                    $"{exception.GetType().Name}: {exception.Message}");
                diagnostics = [];
            }
        }

        // Diagnostics no generic language server could produce: a script naming an asset the
        // project does not contain.
        List<Diagnostic> combined = [.. diagnostics];
        foreach ((Froglet.Text.TextSpan span, string message) in
                 Engine.MissingAssets(parse.SyntaxTree, Engine.ProjectFor(document.FilePath)))
        {
            combined.Add(new Diagnostic(
                "FROG2001", message, document.FilePath, span, document.Text.GetPosition(span.Start)));
        }

        TimeSpan duration = Stopwatch.GetElapsedTime(start);
        cancellationToken.ThrowIfCancellationRequested();

        return new AnalysisResult(
            document, GroupByFile(document, combined), parse.SyntaxTree, duration, appliedSuppressions);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> GroupByFile(
        TextDocumentState document,
        IReadOnlyList<Diagnostic> diagnostics)
    {
        Dictionary<string, List<Diagnostic>> grouped = new(StringComparer.Ordinal)
        {
            // The analysed document always gets an entry, even an empty one: publishing an
            // empty list is how previous squiggles get cleared once the code is fixed.
            [document.FilePath] = [],
        };

        foreach (Diagnostic diagnostic in diagnostics)
        {
            Diagnostic placed = Relocate(diagnostic, document);
            string path = NormalizePath(placed.FilePath, document.FilePath);

            if (!grouped.TryGetValue(path, out List<Diagnostic>? list))
                grouped[path] = list = [];

            list.Add(placed);
        }

        return grouped.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<Diagnostic>)pair.Value,
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Re-anchors a diagnostic that belongs to another file onto the open document.
    /// </summary>
    /// <remarks>
    /// A diagnostic carries offsets into <i>its own</i> file. Moving it to another file without
    /// moving its span puts the squiggle at whatever happens to live at that offset here — a
    /// manifest error landed in the middle of line 7 of a script, underlining the word "var".
    /// It is re-anchored to the first character and its message names the file it really came
    /// from, so the user can act on it.
    /// </remarks>
    private static Diagnostic Relocate(Diagnostic diagnostic, TextDocumentState document)
    {
        if (!IsProjectFile(diagnostic.FilePath))
            return diagnostic;

        TextSpan span = new(0, Math.Min(1, document.Text.Length));

        return diagnostic with
        {
            FilePath = document.FilePath,
            Span = span,
            Position = document.Text.GetPosition(0),
            Message = $"{Path.GetFileName(diagnostic.FilePath)} : {diagnostic.Message}",
        };
    }

    /// <summary>Whether a path is a project manifest rather than a source file.</summary>
    private static bool IsProjectFile(string path)
    {
        string extension = Path.GetExtension(path);
        return extension is ".fletproj" or ".frogproj";
    }

    /// <summary>
    /// Resolves the file a diagnostic names to a comparable absolute path.
    /// </summary>
    /// <remarks>
    /// Synthetic paths such as <c>&lt;memory&gt;</c> belong to the document being analysed:
    /// they come from sources the front-end built itself, and attributing them anywhere else
    /// would hide the error.
    /// </remarks>
    private static string NormalizePath(string diagnosticPath, string documentPath)
    {
        if (string.IsNullOrEmpty(diagnosticPath))
            return documentPath;

        if (diagnosticPath.Length >= 2 && diagnosticPath[0] == '<' && diagnosticPath[^1] == '>')
            return documentPath;

        // A complaint about the project manifest belongs on the file the user is looking at.
        // Left on the manifest's own URI it is invisible — nobody has froglet.fletproj open —
        // while the script it silences shows nothing and looks perfectly fine.
        if (IsProjectFile(diagnosticPath))
            return documentPath;

        try
        {
            return Path.GetFullPath(diagnosticPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return documentPath;
        }
    }
}
