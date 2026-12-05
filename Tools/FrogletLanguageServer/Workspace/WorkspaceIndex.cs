using Froglet.ProjectSystem;
using System.Collections.Concurrent;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Workspace;

/// <summary>One file of the project, parsed and indexed.</summary>
public sealed record IndexedFile(
    string FilePath,
    string Uri,
    SyntaxTree SyntaxTree,
    IReadOnlyList<Declaration> Declarations,
    TextCoordinates Coordinates,
    string Stamp);

/// <summary>A name found somewhere in the project.</summary>
public sealed record WorkspaceHit(string FilePath, string Uri, TextSpan Span, TextCoordinates Coordinates);

/// <summary>
/// Every Froglet file of a project, parsed and searchable.
/// </summary>
/// <remarks>
/// <para>
/// This is what unblocks the plugin migrations. Go-to-definition, references and rename were
/// confined to the open file, and the existing plugins index the whole project — so removing
/// their index would have lost a capability. <c>Editors/PARITY.md</c> named that as the reason
/// nothing could be deleted.
/// </para>
/// <para>
/// <b>Buffers outrank the disk everywhere.</b> A file the user has open and modified is read
/// from its buffer, not from the file on disk, so renaming a symbol used in an unsaved file
/// still finds it. That is the prompt's fifth gap — "the disk is not the truth" — applied to
/// the one feature where it is most visible.
/// </para>
/// </remarks>
public sealed class WorkspaceIndex
{
    private readonly DocumentStore _documents;
    private readonly ConcurrentDictionary<string, IndexedFile> _files = new(StringComparer.Ordinal);

    public WorkspaceIndex(DocumentStore documents) => _documents = documents;

    /// <summary>
    /// Froglet source extensions the index covers.
    /// </summary>
    /// <remarks>
    /// <c>.fleti</c> contracts are deliberately absent: they are not Froglet source, and the Froglet parser
    /// read <c>native fun print(…)</c> as a method <c>print</c> and <c>module std;</c> as a variable — junk
    /// declarations that answered go-to-definition and padded reference lists. Contracts are reached through
    /// <see cref="Engine.NativeContractLocator"/> instead.
    /// </remarks>
    private static readonly string[] Extensions = [".flet"];

    private volatile IReadOnlyList<string> _workspaceRoots = [];

    /// <summary>
    /// The folders the editor opened, from <c>initialize</c>. Searched when a question starts from a file
    /// outside any project — a contract bundled beside the server, or a rendered one in the temp folder.
    /// </summary>
    public IReadOnlyList<string> WorkspaceRoots
    {
        get => _workspaceRoots;
        set => _workspaceRoots = value;
    }

    /// <summary>
    /// The root of the project a file belongs to: the Studio project, else the Froglet project,
    /// else the file's own directory.
    /// </summary>
    public static string RootFor(string filePath)
    {
        try
        {
            DirectoryInfo? directory = new FileInfo(Path.GetFullPath(filePath)).Directory;
            DirectoryInfo? fletRoot = null;

            while (directory is not null)
            {
                if (directory.GetFiles("*.frogproj").Length > 0)
                    return directory.FullName;

                if (fletRoot is null && FletProjectManifest.ExistsIn(directory.FullName))
                    fletRoot = directory;

                directory = directory.Parent;
            }

            return fletRoot?.FullName
                ?? Path.GetDirectoryName(Path.GetFullPath(filePath))
                ?? ".";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            return Path.GetDirectoryName(filePath) ?? ".";
        }
    }

    /// <summary>Every indexed file of the project containing <paramref name="filePath"/>.</summary>
    public IReadOnlyList<IndexedFile> FilesFor(string filePath)
    {
        string root = RootFor(filePath);
        List<IndexedFile> indexed = [];

        foreach (string candidate in EnumerateSources(root))
        {
            IndexedFile? file = Index(candidate);
            if (file is not null)
                indexed.Add(file);
        }

        // A file open outside the detected root — a loose script, or one from another project —
        // still deserves to be searched; leaving it out would silently miss references.
        foreach (string uri in _documents.OpenUris)
        {
            TextDocumentState? open = _documents.TryGet(uri);
            if (open is null || indexed.Any(f => PathsEqual(f.FilePath, open.FilePath)) ||
                !Extensions.Contains(Path.GetExtension(open.FilePath), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            IndexedFile? file = Index(open.FilePath);
            if (file is not null)
                indexed.Add(file);
        }

        return indexed;
    }

    /// <summary>Occurrences of a name across the project.</summary>
    public IReadOnlyList<WorkspaceHit> FindReferences(string filePath, string name)
    {
        if (name.Length == 0)
            return [];

        List<WorkspaceHit> hits = [];

        foreach (IndexedFile file in FilesFor(filePath))
        {
            foreach (TextSpan span in ReferenceFinder.FindByName(file.SyntaxTree, name))
                hits.Add(new WorkspaceHit(file.FilePath, file.Uri, span, file.Coordinates));
        }

        return hits;
    }

    /// <summary>
    /// Where a name is declared, across the project.
    /// </summary>
    /// <remarks>
    /// The file being edited is searched first and wins. A local shadowing an exported name is
    /// the user's intent, and jumping to another file's declaration instead would be
    /// confidently wrong.
    /// </remarks>
    public IReadOnlyList<WorkspaceHit> FindDeclarations(string filePath, string name)
    {
        if (name.Length == 0)
            return [];

        List<WorkspaceHit> local = [];
        List<WorkspaceHit> elsewhere = [];

        foreach (IndexedFile file in FilesFor(filePath))
        {
            bool isCurrent = PathsEqual(file.FilePath, filePath);

            foreach (Declaration declaration in DeclarationIndex.Flatten(file.Declarations))
            {
                if (!string.Equals(declaration.Name, name, StringComparison.Ordinal))
                    continue;

                WorkspaceHit hit = new(file.FilePath, file.Uri, declaration.NameSpan, file.Coordinates);
                (isCurrent ? local : elsewhere).Add(hit);
            }
        }

        return local.Count > 0 ? local : elsewhere;
    }

    /// <summary>
    /// Every use of a native declaration across the projects a question can concern: the project of
    /// <paramref name="filePath"/> when it has one, the editor's workspace folders, and the project of every
    /// open document.
    /// </summary>
    /// <param name="libraryFor">The native surface each file is analysed with.</param>
    public IReadOnlyList<WorkspaceHit> FindNativeReferences(
        string filePath, NativeTarget target, Func<string, StandardLibraryIndex> libraryFor)
    {
        List<WorkspaceHit> hits = [];

        foreach (IndexedFile file in FilesAround(filePath))
        {
            foreach (TextSpan span in NativeSymbolResolver.FindUses(file.SyntaxTree, target, libraryFor(file.FilePath)))
                hits.Add(new WorkspaceHit(file.FilePath, file.Uri, span, file.Coordinates));
        }

        return hits;
    }

    /// <summary>The indexed files of every project a question starting at <paramref name="filePath"/> can concern.</summary>
    private IReadOnlyList<IndexedFile> FilesAround(string filePath)
    {
        List<string> roots = [];
        if (Engine.InterfaceFileReader.ProjectDirectoryOf(filePath) is { } project)
            roots.Add(project);
        roots.AddRange(WorkspaceRoots);

        foreach (string uri in _documents.OpenUris)
        {
            if (_documents.TryGet(uri) is { } open && !Engine.InterfaceFileReader.IsInterfacePath(open.FilePath))
                roots.Add(RootFor(open.FilePath));
        }

        Dictionary<string, IndexedFile> files = new(StringComparer.Ordinal);
        foreach (string root in roots.Distinct(StringComparer.Ordinal))
        {
            foreach (string candidate in EnumerateSources(root))
            {
                if (Index(candidate) is { } file)
                    files.TryAdd(file.FilePath, file);
            }
        }

        foreach (string uri in _documents.OpenUris)
        {
            if (_documents.TryGet(uri) is { } open && Extensions.Contains(Path.GetExtension(open.FilePath),
                    StringComparer.OrdinalIgnoreCase) && Index(open.FilePath) is { } file)
            {
                files.TryAdd(file.FilePath, file);
            }
        }

        return files.Values.OrderBy(file => file.FilePath, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Drops a file from the cache, so the next lookup re-reads it.</summary>
    public void Forget(string filePath) => _files.TryRemove(Path.GetFullPath(filePath), out _);

    private IndexedFile? Index(string filePath)
    {
        string full;
        try
        {
            full = Path.GetFullPath(filePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return null;
        }

        string? stamp = StampFor(full);
        if (stamp is null)
            return null;

        if (_files.TryGetValue(full, out IndexedFile? cached) && cached.Stamp == stamp)
            return cached;

        // Buffer first, disk second — the whole point.
        string? text = _documents.ReadText(full);
        if (text is null)
            return null;

        SourceText source = SourceText.From(text, full);
        SyntaxTree tree = SyntaxTree.Parse(source);

        IndexedFile indexed = new(
            full,
            UriFor(full),
            tree,
            DeclarationIndex.Build(tree.Root),
            new TextCoordinates(source, _documents.Encoding),
            stamp);

        _files[full] = indexed;
        return indexed;
    }

    /// <summary>The URI a hit is reported under.</summary>
    /// <remarks>
    /// The language server spells it exactly as OmniSharp does, since clients compare URIs as
    /// strings. The MCP server compiles this file without the protocol layer and reports paths,
    /// so a plain file URI is enough there.
    /// </remarks>
    private static string UriFor(string fullPath) =>
#if FROGLET_LSP_PROTOCOL_FREE
        new Uri(fullPath).AbsoluteUri;
#else
        OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(fullPath).ToString();
#endif

    /// <summary>
    /// A value that changes whenever the file's content could have changed.
    /// </summary>
    /// <remarks>
    /// An open document is stamped by its LSP version, which moves on every keystroke; a closed
    /// one by its write time and length. Using the write time for an open document would cache
    /// a buffer that is being typed into.
    /// </remarks>
    private string? StampFor(string filePath)
    {
        TextDocumentState? open = _documents.TryGetByPath(filePath);
        if (open is not null)
            return $"buffer:{open.Version}:{open.Content.Length}";

        try
        {
            FileInfo info = new(filePath);
            return info.Exists ? $"disk:{info.LastWriteTimeUtc.Ticks}:{info.Length}" : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<string> EnumerateSources(string root)
    {
        IEnumerable<string> files;

        try
        {
            files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string file in files)
        {
            if (!Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                continue;

            // Generated and vendored trees are not the user's code; indexing them would put
            // "go to definition" inside build output.
            string relative = Path.GetRelativePath(root, file);
            if (relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => segment is "obj" or "bin" or "node_modules" or ".git"))
            {
                continue;
            }

            yield return file;
        }
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
}
