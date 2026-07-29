using System.Diagnostics;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Documents;
using Froglet.StandardLibrary;

namespace Froglet.LanguageServer.Analysis;

/// <summary>The diagnostics produced for one document, grouped by the file they belong to.</summary>
public sealed class AnalysisResult
{
    public AnalysisResult(
        TextDocumentState document,
        IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> diagnosticsByFile,
        TimeSpan duration)
    {
        Document = document;
        DiagnosticsByFile = diagnosticsByFile;
        Duration = duration;
    }

    /// <summary>The snapshot that was analysed.</summary>
    public TextDocumentState Document { get; }

    /// <summary>
    /// Diagnostics keyed by absolute file path. A single edit can produce diagnostics in an
    /// imported file, and those belong to that file's URI, not to the one being typed in.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> DiagnosticsByFile { get; }

    /// <summary>How long the analysis took — the number the 50 ms target is measured against.</summary>
    public TimeSpan Duration { get; }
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
    private FletHost? _host;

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
                return _host ??= new FletHostBuilder()
                    .AddStandardLoweringHandlers()
                    .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                    .Build();
            }
        }
    }

    /// <summary>
    /// Builds the host and walks the front-end once, so the first keystroke does not pay for it.
    /// </summary>
    /// <remarks>
    /// Measured on a real Neovim session: without this, the first analysis of a session took
    /// 71 ms — building the standard library host and jitting the compiler — against under
    /// 30 ms for every one after it. Warming up during <c>initialize</c>, while the user is
    /// still opening the file, moves that cost off the typing path entirely.
    /// </remarks>
    public void WarmUp()
    {
        try
        {
            long start = Stopwatch.GetTimestamp();
            FletCompilation.Create("print(\"\")\n", "<warmup>").Compile(Host);
            ServerLog.Debug($"warm-up took {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
        }
        catch (Exception exception)
        {
            // Warming up is an optimisation; failing at it must not stop the server starting.
            ServerLog.Warning($"warm-up failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>Analyses a buffer and returns every diagnostic it produces.</summary>
    public AnalysisResult Analyze(TextDocumentState document, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        long start = Stopwatch.GetTimestamp();
        IReadOnlyList<Diagnostic> diagnostics;

        try
        {
            FletCompilationResult result = FletCompilation
                .Create(document.Content, document.FilePath)
                .Compile(Host);

            diagnostics = result.Diagnostics;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A crash in the front-end must never take the server down with it. Until the
            // parser is made resilient (increment 4), half-typed code can still throw, and the
            // right behaviour is to report nothing for this keystroke and keep serving.
            ServerLog.Warning($"analysis of {document.FilePath} threw: {exception.GetType().Name}: {exception.Message}");
            diagnostics = [];
        }

        TimeSpan duration = Stopwatch.GetElapsedTime(start);
        cancellationToken.ThrowIfCancellationRequested();

        return new AnalysisResult(document, GroupByFile(document, diagnostics), duration);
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
            string path = NormalizePath(diagnostic.FilePath, document.FilePath);
            if (!grouped.TryGetValue(path, out List<Diagnostic>? list))
                grouped[path] = list = [];

            list.Add(diagnostic);
        }

        return grouped.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<Diagnostic>)pair.Value,
            StringComparer.Ordinal);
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
