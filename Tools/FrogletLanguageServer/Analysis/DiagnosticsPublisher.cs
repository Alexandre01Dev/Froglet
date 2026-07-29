using System.Collections.Concurrent;
using Froglet.LanguageServer.Documents;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;
using LspDiagnostic = OmniSharp.Extensions.LanguageServer.Protocol.Models.Diagnostic;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Pushes analysis results to the client as <c>textDocument/publishDiagnostics</c>.</summary>
public sealed class DiagnosticsPublisher
{
    private readonly ILanguageServerFacade _server;
    private readonly DocumentStore _documents;

    /// <summary>
    /// URIs this server has published a non-empty list to, per analysed document.
    /// </summary>
    /// <remarks>
    /// An edit can put errors in an imported file and a later edit can take them away again.
    /// Without remembering where squiggles were sent, those in the imported file would stay on
    /// screen forever: the protocol only clears diagnostics for a URI that is published to
    /// again, with an empty list.
    /// </remarks>
    private readonly ConcurrentDictionary<string, IReadOnlyCollection<string>> _publishedFor =
        new(StringComparer.Ordinal);

    public DiagnosticsPublisher(ILanguageServerFacade server, DocumentStore documents)
    {
        _server = server;
        _documents = documents;
    }

    public Task PublishAsync(AnalysisResult result, CancellationToken cancellationToken)
    {
        HashSet<string> published = new(StringComparer.Ordinal);

        foreach ((string filePath, IReadOnlyList<FrogletDiagnostic> diagnostics) in result.DiagnosticsByFile)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.CompletedTask;

            TextCoordinates? coordinates = CoordinatesFor(filePath, result.Document);
            if (coordinates is null)
            {
                ServerLog.Warning(
                    $"{diagnostics.Count} diagnostic(s) for '{filePath}', whose text cannot be read; " +
                    "they are not shown");
                continue;
            }

            // For the analysed document, echo back the URI the client sent, character for
            // character. Rebuilding one from the path looks equivalent and is not: a client
            // may spell a path the round trip does not reproduce — percent-encoded accents, a
            // drive letter's case, or a symlinked temp directory — and the client matches
            // diagnostics to buffers by exact URI. Rebuilding meant a real Neovim session
            // showed no squiggles at all while the server believed it had published them.
            bool isAnalysedDocument = string.Equals(filePath, result.Document.FilePath, StringComparison.Ordinal);
            string uri = isAnalysedDocument ? result.Document.Uri : ToUri(filePath);
            Publish(uri, diagnostics, coordinates, result.Document.Version, isAnalysedDocument);

            if (diagnostics.Count > 0)
                published.Add(uri);
        }

        ClearStaleFiles(result, published);
        _publishedFor[result.Document.Uri] = published;

        return Task.CompletedTask;
    }

    /// <summary>Clears every diagnostic attributed to a document, typically when it closes.</summary>
    public void Clear(TextDocumentState document)
    {
        if (_publishedFor.TryRemove(document.Uri, out IReadOnlyCollection<string>? uris))
        {
            foreach (string uri in uris)
                PublishEmpty(uri);
        }

        PublishEmpty(document.Uri);
    }

    private void ClearStaleFiles(AnalysisResult result, IReadOnlySet<string> published)
    {
        if (!_publishedFor.TryGetValue(result.Document.Uri, out IReadOnlyCollection<string>? previous))
            return;

        foreach (string uri in previous)
        {
            if (!published.Contains(uri) && uri != result.Document.Uri)
                PublishEmpty(uri);
        }
    }

    private void Publish(
        string uri,
        IReadOnlyList<FrogletDiagnostic> diagnostics,
        TextCoordinates coordinates,
        int version,
        bool isAnalysedDocument)
    {
        List<LspDiagnostic> translated = diagnostics
            .Select(diagnostic => DiagnosticTranslator.Translate(diagnostic, coordinates))
            .ToList();

        _server.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Uri = DocumentUri.Parse(uri),
            // The version only makes sense for the document the client just changed; an
            // imported file has a version of its own that this analysis knows nothing about.
            Version = isAnalysedDocument ? version : null,
            Diagnostics = new Container<LspDiagnostic>(translated),
        });
    }

    private void PublishEmpty(string uri) =>
        _server.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Uri = DocumentUri.Parse(uri),
            Diagnostics = new Container<LspDiagnostic>(),
        });

    /// <summary>
    /// Coordinates for the file a diagnostic belongs to — from the open buffer when there is
    /// one, from disk otherwise, so an error in an unopened import still lands on the right
    /// characters.
    /// </summary>
    private TextCoordinates? CoordinatesFor(string filePath, TextDocumentState document)
    {
        if (string.Equals(filePath, document.FilePath, StringComparison.Ordinal))
            return document.Coordinates;

        TextDocumentState? open = _documents.TryGetByPath(filePath);
        if (open is not null)
            return open.Coordinates;

        string? text = _documents.ReadText(filePath);
        return text is null
            ? null
            : new TextCoordinates(SourceText.From(text, filePath), _documents.Encoding);
    }

    private static string ToUri(string filePath) => DocumentUri.FromFileSystemPath(filePath).ToString();
}
