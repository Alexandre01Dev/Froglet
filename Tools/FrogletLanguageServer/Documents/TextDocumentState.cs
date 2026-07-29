using Froglet.Text;

namespace Froglet.LanguageServer.Documents;

/// <summary>An immutable snapshot of one open document.</summary>
/// <remarks>
/// Snapshots are replaced wholesale rather than mutated, so an analysis that started on
/// version N keeps working on a coherent text even while version N+1 arrives.
/// </remarks>
public sealed class TextDocumentState
{
    public TextDocumentState(
        string uri,
        string filePath,
        string languageId,
        int version,
        string content,
        PositionEncoding encoding)
    {
        Uri = uri;
        FilePath = filePath;
        LanguageId = languageId;
        Version = version;
        Content = content;
        Text = SourceText.From(content, filePath);
        Coordinates = new TextCoordinates(Text, encoding);
    }

    /// <summary>The document URI exactly as the client spelled it.</summary>
    public string Uri { get; }

    /// <summary>Local file system path derived from <see cref="Uri"/>.</summary>
    public string FilePath { get; }

    /// <summary>The client-declared language identifier.</summary>
    public string LanguageId { get; }

    /// <summary>Client-assigned version; increases with every change.</summary>
    public int Version { get; }

    /// <summary>The buffer contents — the authoritative text, disk notwithstanding.</summary>
    public string Content { get; }

    /// <summary>The same contents as the front-end sees them.</summary>
    public SourceText Text { get; }

    /// <summary>Position conversion bound to this snapshot.</summary>
    public TextCoordinates Coordinates { get; }

    /// <summary>Produces the next snapshot after a full-content change.</summary>
    public TextDocumentState WithContent(string content, int version) =>
        new(Uri, FilePath, LanguageId, version, content, Coordinates.Encoding);
}
