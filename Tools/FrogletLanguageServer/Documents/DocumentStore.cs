using System.Collections.Concurrent;

namespace Froglet.LanguageServer.Documents;

/// <summary>
/// Holds every document the client has opened.
/// </summary>
/// <remarks>
/// The rule this class exists to enforce: <b>the buffer is the truth, not the file</b>. An
/// unsaved edit is what the user is looking at, so analysis, and above all cross-file import
/// resolution, must read the buffer whenever there is one and only then fall back to disk.
/// </remarks>
public sealed class DocumentStore
{
    private readonly ConcurrentDictionary<string, TextDocumentState> _byUri = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _uriByPath = new(PathComparer);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    /// <summary>Position encoding negotiated at initialisation; applies to every document.</summary>
    public PositionEncoding Encoding { get; set; } = PositionEncoding.Utf16;

    /// <summary>Number of currently open documents.</summary>
    public int Count => _byUri.Count;

    /// <summary>URIs of every open document.</summary>
    public IReadOnlyCollection<string> OpenUris => _byUri.Keys.ToArray();

    /// <summary>Records a newly opened document and returns its snapshot.</summary>
    public TextDocumentState Open(string uri, string filePath, string languageId, int version, string content)
    {
        TextDocumentState state = new(uri, filePath, languageId, version, content, Encoding);
        _byUri[uri] = state;
        _uriByPath[NormalizePathKey(filePath)] = uri;
        return state;
    }

    /// <summary>
    /// Replaces a document's contents. Returns <see langword="null"/> when the document is not
    /// open, which happens legitimately if a change races a close.
    /// </summary>
    public TextDocumentState? Replace(string uri, int version, string content)
    {
        while (_byUri.TryGetValue(uri, out TextDocumentState? existing))
        {
            if (version <= existing.Version)
                return null;

            TextDocumentState updated = existing.WithContent(content, version);
            if (_byUri.TryUpdate(uri, updated, existing))
                return updated;
        }

        return null;
    }

    /// <summary>Forgets a document. Later lookups for its path fall back to disk again.</summary>
    public TextDocumentState? Close(string uri)
    {
        if (!_byUri.TryRemove(uri, out TextDocumentState? removed))
            return null;

        _uriByPath.TryRemove(NormalizePathKey(removed.FilePath), out _);
        return removed;
    }

    /// <summary>Gets the snapshot for a URI, if the document is open.</summary>
    public TextDocumentState? TryGet(string uri) =>
        _byUri.TryGetValue(uri, out TextDocumentState? state) ? state : null;

    /// <summary>Gets the snapshot for a file system path, if that file is open.</summary>
    public TextDocumentState? TryGetByPath(string filePath)
    {
        string full = NormalizePathKey(filePath);
        return _uriByPath.TryGetValue(full, out string? uri) ? TryGet(uri) : null;
    }

    private static string NormalizePathKey(string filePath)
    {
        try
        {
            return Path.GetFullPath(filePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return filePath;
        }
    }

    /// <summary>
    /// Reads a file the way the server must always read one: the open buffer first, the disk
    /// only as a fallback. Returns <see langword="null"/> when neither yields text.
    /// </summary>
    public string? ReadText(string filePath)
    {
        TextDocumentState? open = TryGetByPath(filePath);
        if (open is not null)
            return open.Content;

        try
        {
            string full = Path.GetFullPath(filePath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
