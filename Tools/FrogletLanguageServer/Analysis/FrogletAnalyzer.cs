using System.Diagnostics;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Extensions;
using Froglet.LanguageServer.Documents;
using Froglet.ProjectSystem;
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
        IReadOnlyList<FletAppliedSuppression>? appliedSuppressions = null,
        FletValidationPolicy? validationPolicy = null)
    {
        Document = document;
        DiagnosticsByFile = diagnosticsByFile;
        SyntaxTree = syntaxTree;
        Duration = duration;
        AppliedSuppressions = appliedSuppressions ?? Array.Empty<FletAppliedSuppression>();
        ValidationPolicy = validationPolicy ?? FletValidationPolicy.Empty;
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
    public FletValidationPolicy ValidationPolicy { get; }
}

/// <summary>
/// What a file is compiled for, from the variants of the language registry that match its name
/// (LILYFRAME_FLETX_MOSS_PLAN.md §4.1): <c>name.web.flet</c> is analysed for the web target, <c>name.mobile.flet</c>
/// carries its form, a <c>.fletx</c> file is markup.
/// </summary>
/// <param name="Target">The host, <c>std.platform</c> and per-target modules the file is compiled with.</param>
/// <param name="FormFactor"><c>mobile</c>, <c>tablet</c> or <c>desktop</c>, or null; chosen at run time, carried for later checks.</param>
/// <param name="Markup">A <c>.fletx</c> component. Its markup syntax does not exist yet (plan step J5).</param>
public sealed record FrogletAnalysisOptions(
    FletBuildTarget Target = FletBuildTarget.Native,
    string? FormFactor = null,
    bool Markup = false)
{
    /// <summary>A plain <c>.flet</c> file: native, no form, no markup.</summary>
    public static FrogletAnalysisOptions Default { get; } = new();
}

/// <summary>
/// What a target needs beyond the compiler core: the web target's host modules and the web build's own checks live in
/// <c>Froglet.Js</c>, which the server references and the hosts that link this file (MCP, playground) do not.
/// </summary>
public interface IFrogletTargetSupport
{
    /// <summary>Adds the modules a host building for <paramref name="target"/> registers (<c>webplatform</c> for the web).</summary>
    void Configure(FletHostBuilder builder, FletBuildTarget target);

    /// <summary>
    /// The backend's own diagnostics for a file that compiled (the web build's FLETJS refusals), empty when the target
    /// has none.
    /// </summary>
    IReadOnlyList<Diagnostic> CheckBackend(string source, string filePath, FletHost host, FletBuildTarget target);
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
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _studioDirectories =
        new(StringComparer.Ordinal);
    private readonly Lock _libraryGate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, FletHost> _hostsByProject =
        new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Language.StandardLibraryIndex>
        _librariesByProject = new(StringComparer.Ordinal);
    /// <summary>The information a <c>.fletx</c> file gets while its markup does not exist.</summary>
    public const string MarkupNotImplementedCode = "FROG2101";

    private readonly System.Collections.Concurrent.ConcurrentDictionary<FletBuildTarget, FletHost> _hostsByTarget = new();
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

    /// <summary>
    /// What each file is compiled for (its target, form and markup), from the language registry; null analyses every
    /// file as a plain native <c>.flet</c>, as the hosts that link this file without the registry do.
    /// </summary>
    public Func<string, FrogletAnalysisOptions>? OptionsFor { get; init; }

    /// <summary>The modules and backend checks of the targets other than native (the web, from Froglet.Js).</summary>
    public IFrogletTargetSupport? TargetSupport { get; init; }

    /// <summary>The options a file is analysed with.</summary>
    public FrogletAnalysisOptions OptionsOf(string sourceFilePath) =>
        OptionsFor?.Invoke(sourceFilePath) ?? FrogletAnalysisOptions.Default;

    private FletHostBuilder Configure(FletHostBuilder builder)
    {
        _configureHost?.Invoke(builder);
        return builder;
    }
    private Engine.EngineAwareness? _engine;

    /// <summary>
    /// A builder with what every host of the server has, as <c>frog</c> registers it (Tools/FrogCli/Cli.cs,
    /// CreateHost): the standard library exposed globally, <c>std.dom</c> and <c>std.json</c>; <c>std.platform</c>
    /// comes with std, generated for <paramref name="target"/>, and the target's own modules (the web's
    /// <c>webplatform</c>) from <see cref="TargetSupport"/>.
    /// </summary>
    /// <remarks>
    /// Standard library output is discarded: the server compiles but never runs a program, and
    /// a language server that could print to its own stdout would corrupt the protocol stream.
    /// </remarks>
    private FletHostBuilder NewBuilder(FletBuildTarget target)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .ForTarget(target)
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardCsvModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardDatasetModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardDotEnvModule())
            .AddModule(new Froglet.StandardLibrary.Files.StandardFsModule())
            .AddModule(new Froglet.StandardLibrary.Files.StandardEnvModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardIniModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardKdlModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardTomlModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardXmlModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardYamlModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule());
        TargetSupport?.Configure(builder, target);
        return builder;
    }

    /// <summary>The modules every host registers itself, which no contract may register again.</summary>
    private static readonly string[] RegisteredByEveryHost =
    [
        "std", Froglet.StandardLibrary.Dom.DomApi.ModuleName, Froglet.StandardLibrary.Dom.StandardJsonModule.ModuleName,
        "std.csv", "std.dataset", "std.dotenv", "std.env", "std.fs", "std.ini", "std.kdl", "std.toml", "std.xml", "std.yaml",
        Froglet.StandardLibrary.Trace.TraceApi.ModuleName,
        Froglet.StandardLibrary.Platform.StandardPlatformModule.WebHostModule,
        Froglet.StandardLibrary.Platform.StandardPlatformModule.NativeHostModule,
        Froglet.StandardLibrary.SystemInfo.SystemApi.NativeHostModule,
        Froglet.StandardLibrary.Projects.ProjectApi.NativeHostModule,
        Froglet.StandardLibrary.Unbound.UnboundApi.NativeHostModule,
        Froglet.StandardLibrary.Mathematics.StandardMathModule.NativeHostModule,
    ];

    /// <summary>
    /// The native compilation host, built once and reused.
    /// </summary>
    private FletHost Host
    {
        get
        {
            lock (_hostGate)
            {
                return _host ??= Configure(NewBuilder(FletBuildTarget.Native)).Build();
            }
        }
    }

    /// <summary>The plain host of a target: the native one is <see cref="Host"/>.</summary>
    private FletHost HostForTarget(FletBuildTarget target) =>
        target == FletBuildTarget.Native
            ? Host
            : _hostsByTarget.GetOrAdd(target, _ => Configure(NewBuilder(target)).Build());

    /// <summary>
    /// Runs one unpublished analysis so the first real one of the session does not pay for the cold start.
    /// </summary>
    /// <remarks>
    /// The first analysis of a process discovers the contracts of its folder, builds their host and jits the parser
    /// and every compiler phase: about 190 ms for <c>Examples/Froglet/hello.flet</c> on an idle Linux machine (up to
    /// 1.2 s under load), against 7 to 9 ms once warm. The document is analysed in <paramref name="workspacePath"/>
    /// so the host it builds is the one the root's files share; it is never stored, written or published. Failing to
    /// warm up only costs time.
    /// </remarks>
    public void WarmUp(string? workspacePath)
    {
        try
        {
            long start = Stopwatch.GetTimestamp();
            string directory = string.IsNullOrWhiteSpace(workspacePath) ? AppContext.BaseDirectory : workspacePath;
            string path = Path.Combine(directory, "__froglet_warmup__.flet");
            TextDocumentState document = new(path, path, "froglet", 0, WarmUpSource, PositionEncoding.Utf16);
            _ = Analyze(document, CancellationToken.None);
            ServerLog.Debug($"warm-up took {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
        }
        catch (Exception exception)
        {
            ServerLog.Warning($"warm-up failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>
    /// The source <see cref="WarmUp"/> analyses: a little of what an ordinary file has, and nothing wrong with it.
    /// </summary>
    /// <remarks>
    /// The compiler is jitted one construct at a time, and only a file that compiles goes through every phase:
    /// warming up on <c>print("")</c> built the host but still left the first real file 56 to 175 ms of jitting
    /// (on a loaded machine).
    /// </remarks>
    private const string WarmUpSource = """
        class WarmUpCounter {
            var value: Int = 0;

            init(start: Int) {
                this.value = start;
            }

            fun add(amount: Int): Int {
                this.value = this.value + amount;
                return this.value;
            }
        }

        fun scale(ref value: Int, factor: Int): Bool {
            value = value * factor;
            return value > 0 && factor != 0;
        }

        var label = "warm-up";
        Int total = 0;
        List<Int> values = [1, 2, 3];
        Map scores = { frog: 1 };
        for (index in 0..values.length - 1) {
            total = total + values[index];
        }
        for (item in values) {
            if (item % 2 == 0) {
                print("even ${item}");
            } else {
                print("odd", item);
            }
        }
        while (total > 10) {
            total = total - 1;
        }
        WarmUpCounter counter = WarmUpCounter(total);
        print(label, counter.add(values[-1]), scale(ref total, 2), scores["frog"]);
        """;

    /// <summary>
    /// The host's native surface, indexed once for completion and hover.
    /// </summary>
    /// <remarks>
    /// Read from the live host rather than from generated <c>.fleti</c> files on disk, so what
    /// the editor offers is what the compiler will accept — with no generation step in between
    /// that could be out of date.
    /// </remarks>
    public Language.StandardLibraryIndex Library
    {
        get
        {
            // Locked: the warm-up reaches it while the protocol layer's handlers are being built.
            lock (_libraryGate)
                return _library ??= Language.StandardLibraryIndex.Build(Host);
        }
    }

    /// <summary>Knowledge of the Studio project a file belongs to.</summary>
    public Engine.EngineAwareness Engine
    {
        get
        {
            Language.StandardLibraryIndex library = Library;
            lock (_libraryGate)
                return _engine ??= new Engine.EngineAwareness(library);
        }
    }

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
        FletBuildTarget target = OptionsOf(sourceFilePath).Target;
        IReadOnlyList<string> interfaces = Froglet.LanguageServer.Engine.InterfaceFileReader.Discover(sourceFilePath);
        if (interfaces.Count == 0)
            return HostForTarget(target);

        // Keyed by the target too: a web file of a project and a native one see the same contracts with different
        // std.platform and per-target modules.
        // Studio and a plain Froglet project can discover exactly the same bundled contracts.
        bool studio = _studioDirectories.GetOrAdd(Path.GetDirectoryName(sourceFilePath) ?? "",
            _ => Froglet.LanguageServer.Engine.StudioProject.FindManifest(sourceFilePath) is not null);
        string key = target.Name() + "|" + studio + "|" + string.Join('|', interfaces);

        return _hostsByProject.GetOrAdd(key, _ =>
        {
            FletHostBuilder builder = NewBuilder(target);

            // One registration per module name. A file at a repository's root sees both Froglet/Interfaces and
            // Editors/VSCode/interfaces, which declare the same modules: registering both made Build throw
            // "Module 'http' is already registered" and the file got no analysis at all.
            HashSet<string> registered = new(RegisteredByEveryHost, StringComparer.Ordinal);

            foreach (string path in Froglet.LanguageServer.Engine.InterfaceFileReader.ByPrecedence(interfaces))
            {
                Froglet.LanguageServer.Engine.InterfaceModule? declarations =
                    Froglet.LanguageServer.Engine.InterfaceFileReader.Read(path);

                // `std` is already registered from the real module; adding it twice would
                // throw, and the real one is better than a transcription of it.
                if (declarations is null || !registered.Add(declarations.ModuleName))
                {
                    if (declarations is not null && declarations.ModuleName is not "std")
                        ServerLog.Debug($"'{declarations.ModuleName}' from {path} is already registered from an earlier contract");
                    continue;
                }

                try
                {
                    // Bundled and repository engine contracts are available for explicit includes.
                    // Only Studio projects and generated host contracts supply engine globals implicitly.
                    bool global = declarations.ModuleName is not ("core" or "studio") || studio ||
                        path.Contains(Path.Combine("obj", "Froglet", "interfaces"), StringComparison.OrdinalIgnoreCase);
                    builder.AddModule(new Froglet.LanguageServer.Engine.InterfaceBackedModule(declarations), exposeGlobally: global);
                    ServerLog.Debug($"registered native module '{declarations.ModuleName}' from {Path.GetFileName(path)}");
                }
                catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
                {
                    // A malformed or duplicated declaration must not stop the server; the file
                    // is simply analysed without that module.
                    ServerLog.Warning($"could not register '{path}': {exception.Message}");
                }
            }

            try
            {
                return Configure(builder).Build();
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                // Two contracts declaring one native type or event make the host refuse to build. The file is
                // then analysed with the plain host: missing names beat no analysis at all.
                ServerLog.Warning($"the native contracts for {sourceFilePath} conflict ({exception.Message}); analysing without them");
                return HostForTarget(target);
            }
        });
    }

    /// <summary>The native surface available to a given file, interfaces included.</summary>
    public Language.StandardLibraryIndex LibraryFor(string sourceFilePath)
    {
        FletHost host = HostFor(sourceFilePath);
        return ReferenceEquals(host, _host)
            ? Library
            : _librariesByProject.GetOrAdd(
                OptionsOf(sourceFilePath).Target.Name() + "|" + sourceFilePath,
                _ => Language.StandardLibraryIndex.Build(host));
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

        // A .fleti contract is not Froglet source: the Froglet parser has no `native` declarations and would
        // underline every line of the std contract a Ctrl-click just opened. Contracts are read by
        // InterfaceFileReader, which skips what it cannot read; there is nothing to report on them here.
        if (Froglet.LanguageServer.Engine.InterfaceFileReader.IsInterfacePath(document.FilePath))
        {
            return new AnalysisResult(
                document,
                GroupByFile(document, []),
                SyntaxTree.Parse(SourceText.From(string.Empty, document.FilePath)),
                Stopwatch.GetElapsedTime(start));
        }

        // Parse first, and keep the tree whatever happens next. This is the tree the editor
        // features read: it exists for source that does not compile, which is precisely when
        // the user is asking for completion.
        FrogletAnalysisOptions options = OptionsOf(document.FilePath);
        FletHost host = HostFor(document.FilePath);
        FletParseResult parse = FletSyntaxAnalysis.Parse(document.Content, document.FilePath, host);
        IReadOnlyList<Diagnostic> diagnostics = parse.Diagnostics;
        IReadOnlyList<FletAppliedSuppression> appliedSuppressions = parse.AppliedSuppressions;
        FletValidationPolicy validationPolicy = FletValidationPolicy.Empty;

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
                validationPolicy = result.ValidationPolicy;

                // The compilation repeats the project diagnostics it already knows about, so
                // union rather than concatenate.
                diagnostics = result.Diagnostics.Count == 0
                    ? parse.ProjectDiagnostics
                    : result.Diagnostics;

                // A file that compiles for its target can still be refused by that target's backend: the web build
                // says what it cannot emit yet (FLETJS), and the editor says it where frog build --target web would.
                if (result.IsSuccess && options.Target != FletBuildTarget.Native && TargetSupport is not null)
                {
                    IReadOnlyList<Diagnostic> backend =
                        TargetSupport.CheckBackend(document.Content, document.FilePath, host, options.Target);
                    if (backend.Count > 0)
                        diagnostics = [.. diagnostics, .. backend];
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A crash in a semantic phase must never take the server down with it: the
                // syntax tree is still good, so the editor keeps working with what it has.
                ServerLog.Warning(
                    $"semantic analysis of {document.FilePath} threw: " +
                    $"{exception.GetType().Name}: {exception.Message}");
                TextSpan span = new(0, Math.Min(1, document.Text.Length));
                diagnostics = [.. diagnostics, new Diagnostic(
                    "FROG2103",
                    "Semantic analysis failed internally; diagnostics are incomplete. See the Froglet Language Server output.",
                    document.FilePath, span, document.Text.GetPosition(span.Start))];
            }
        }

        // Diagnostics no generic language server could produce: a script naming an asset the
        // project does not contain.
        List<Diagnostic> combined = [.. diagnostics];
        if (parse.SyntaxTree.Diagnostics.Count == 0)
            combined.AddRange(Language.AutoImportHelper.FindUnusedImports(document, parse.SyntaxTree)
                .Where(warning => !combined.Any(existing => existing.Code == warning.Code &&
                    existing.FilePath == warning.FilePath && existing.Span == warning.Span)));
        foreach ((Froglet.Text.TextSpan span, string message) in
                 Engine.MissingAssets(parse.SyntaxTree, Engine.ProjectFor(document.FilePath)))
        {
            combined.Add(new Diagnostic(
                "FROG2001", message, document.FilePath, span, document.Text.GetPosition(span.Start)));
        }

        // A .fletx file is registered so that editors know it, before its markup exists (plan step J5): it is
        // analysed as the Froglet it can only contain today, and the editor says so once, quietly.
        if (options.Markup)
        {
            TextSpan first = new(0, Math.Min(1, document.Text.Length));
            combined.Add(new Diagnostic(
                MarkupNotImplementedCode,
                ".fletx markup is not implemented yet (LILYFRAME_FLETX_MOSS_PLAN.md, step J5): this file is analysed " +
                "as plain Froglet.",
                document.FilePath, first, document.Text.GetPosition(0))
            {
                Severity = FletDiagnosticSeverity.Information,
            });
        }

        TimeSpan duration = Stopwatch.GetElapsedTime(start);
        cancellationToken.ThrowIfCancellationRequested();

        return new AnalysisResult(
            document, GroupByFile(document, combined), parse.SyntaxTree, duration, appliedSuppressions, validationPolicy);
    }

    private static Dictionary<string, IReadOnlyList<Diagnostic>> GroupByFile(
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
        return FletProjectManifest.IsManifestFileName(path) || extension is ".fletproj" or ".frogproj";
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
        // Left on the manifest's own URI it is invisible — nobody has project.pad open —
        // while the script it silences shows nothing and looks perfectly fine.
        if (IsProjectFile(diagnosticPath))
            return documentPath;

        try
        {
            string fullDiagnosticPath = Path.GetFullPath(diagnosticPath);
            string fullDocumentPath = Path.GetFullPath(documentPath);
            StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(fullDiagnosticPath, fullDocumentPath, comparison)
                ? documentPath
                : fullDiagnosticPath;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return documentPath;
        }
    }
}
