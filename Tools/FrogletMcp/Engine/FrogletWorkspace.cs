using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.LanguageServer.Workspace;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Mcp.Engine;

/// <summary>A diagnostic placed in its file, with the file's text at hand to turn spans into lines.</summary>
internal sealed record PlacedDiagnostic(string FilePath, Diagnostic Diagnostic);

/// <summary>
/// The language server's engine, driven for an agent instead of an editor: the same
/// <see cref="FrogletAnalyzer"/>, <see cref="WorkspaceIndex"/> and <see cref="LanguageFeatures"/> the
/// editors use, over files on disk, with an optional unsaved text for the one file a call is about.
/// </summary>
/// <remarks>
/// Calls that touch the engine take turns (<see cref="EnterAsync"/>): a call that lends a buffer to the
/// shared document store must not see another call's buffer for the same file.
/// </remarks>
internal sealed class FrogletWorkspace
{
    /// <summary>Folders never searched for sources: build output, vendored code, installed packages.</summary>
    private static readonly HashSet<string> IgnoredFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules",
    };

    private readonly DocumentStore _documents = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<LanguageFeatures> _features;
    private readonly Lazy<SymbolNavigation> _navigation;

    public FrogletWorkspace(string workingDirectory, Action<FletHostBuilder>? configureHost = null)
    {
        WorkingDirectory = Path.GetFullPath(workingDirectory);
        // Native libraries are allowed as frog allows them, so an `extern` the project declares with a
        // `native` line checks exactly as `frog run` compiles it.
        Analyzer = new FrogletAnalyzer(builder =>
        {
            builder.AllowNativeLibraries();
            configureHost?.Invoke(builder);
        });
        Index = new WorkspaceIndex(_documents);
        // The folder the client started the server in stands for an editor's workspace folder — when it is a
        // project: a question starting from a contract outside every project (one a repository keeps, one
        // rendered for a loose script) still finds that project's uses. A home folder is never walked.
        if (InterfaceFileReader.ProjectDirectoryOf(Path.Combine(WorkingDirectory, "_")) is { } project)
            Index.WorkspaceRoots = [project];
        _features = new Lazy<LanguageFeatures>(() => new LanguageFeatures(Analyzer.Library));
        _navigation = new Lazy<SymbolNavigation>(() => new SymbolNavigation(
            Features, Index, new NativeContractLocator(), Analyzer.LibraryFor, Analyzer.HostFor, ReadText));
    }

    /// <summary>Where relative paths start: the folder the client started the server in.</summary>
    public string WorkingDirectory { get; }

    public FrogletAnalyzer Analyzer { get; }

    public WorkspaceIndex Index { get; }

    public LanguageFeatures Features => _features.Value;

    /// <summary>Go-to-definition and find-references exactly as the editors answer them, natives included.</summary>
    public SymbolNavigation Navigation => _navigation.Value;

    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        return new Releaser(_gate);
    }

    /// <summary>An absolute path for a path given by the client; relative paths start at the working directory.</summary>
    public string Resolve(string path)
    {
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(WorkingDirectory, path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new McpToolException($"'{path}' is not a valid path: {exception.Message}");
        }
    }

    /// <summary>A Froglet source file that exists.</summary>
    public string ResolveSourceFile(string path)
    {
        string full = Resolve(path);
        if (Directory.Exists(full))
            throw new McpToolException($"'{path}' is a folder; this tool needs a .flet file.");
        if (!full.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
            throw new McpToolException($"'{path}' is not a Froglet source file (.flet).");
        if (!File.Exists(full))
            throw new McpToolException($"The file '{full}' does not exist.");
        return full;
    }

    /// <summary>
    /// The source files a path stands for: the file itself, or every <c>.flet</c> under a folder, hidden
    /// folders and build output excepted.
    /// </summary>
    public IReadOnlyList<string> SourceFiles(string path, int limit)
    {
        string full = Resolve(path);
        if (File.Exists(full))
            return [ResolveSourceFile(full)];
        if (!Directory.Exists(full))
            throw new McpToolException($"'{full}' is neither a file nor a folder.");

        List<string> found = [];
        Walk(full);
        found.Sort(StringComparer.Ordinal);
        return found;

        void Walk(string directory)
        {
            if (found.Count >= limit)
                return;
            foreach (string file in Directory.EnumerateFiles(directory, "*.flet"))
            {
                if (found.Count >= limit)
                    return;
                found.Add(file);
            }
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.StartsWith('.') || IgnoredFolders.Contains(name))
                    continue;
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    continue;
                Walk(child);
            }
        }
    }

    /// <summary>A snapshot of <paramref name="fullPath"/>: <paramref name="unsaved"/> when given, the disk otherwise.</summary>
    public TextDocumentState Snapshot(string fullPath, string? unsaved = null)
    {
        string content = unsaved ?? ReadText(fullPath)
            ?? throw new McpToolException($"The file '{fullPath}' cannot be read.");
        return new TextDocumentState(
            new Uri(fullPath).AbsoluteUri, fullPath, FrogletServerInfo.LanguageId, 1, content, PositionEncoding.Utf16);
    }

    /// <summary>
    /// Lends <paramref name="unsaved"/> to the document store for the duration of a call, so the project
    /// index reads it instead of the disk. Disposing the result takes it back.
    /// </summary>
    public IDisposable Lend(TextDocumentState document, bool unsaved)
    {
        if (!unsaved)
            return new Releaser(null);
        _documents.Open(document.Uri, document.FilePath, document.LanguageId, document.Version, document.Content);
        Index.Forget(document.FilePath);
        return new Returner(this, document);
    }

    /// <summary>The text of a file: a lent buffer first, the disk second.</summary>
    public string? ReadText(string fullPath)
    {
        try
        {
            return _documents.ReadText(fullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Every diagnostic of one file, those of the files it imports included.</summary>
    public IReadOnlyList<PlacedDiagnostic> Check(TextDocumentState document, CancellationToken cancellationToken)
    {
        AnalysisResult result = Analyzer.Analyze(document, cancellationToken);
        List<PlacedDiagnostic> placed = [];
        foreach ((string file, IReadOnlyList<Diagnostic> diagnostics) in result.DiagnosticsByFile)
            placed.AddRange(diagnostics.Select(diagnostic => new PlacedDiagnostic(file, diagnostic)));
        return placed;
    }

    /// <summary>The syntax tree of a snapshot, as the editor features read it.</summary>
    public SyntaxTree Parse(TextDocumentState document) => Analyzer.ParseForFeatures(document).SyntaxTree;

    /// <summary>The offset of a 1-based line and column, checked against the text.</summary>
    public static int Offset(SourceText text, long line, long column)
    {
        if (line < 1 || line > text.LineCount)
            throw new McpToolException($"Line {line} is outside the file, which has {text.LineCount} line(s).");
        int start = text.GetLineStart((int)line - 1);
        int end = text.GetLineEnd((int)line - 1);
        if (column < 1)
            throw new McpToolException("Columns start at 1.");
        return (int)Math.Min(start + column - 1, end);
    }

    private sealed class Releaser(SemaphoreSlim? gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }

    private sealed class Returner(FrogletWorkspace workspace, TextDocumentState document) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1)
                return;
            workspace._documents.Close(document.Uri);
            workspace.Index.Forget(document.FilePath);
        }
    }
}
