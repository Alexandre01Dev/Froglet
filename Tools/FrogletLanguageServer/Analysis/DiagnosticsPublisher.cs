using System.Threading.Channels;
using Froglet.LanguageServer.Documents;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;
using LspDiagnostic = OmniSharp.Extensions.LanguageServer.Protocol.Models.Diagnostic;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Serializes diagnostic and clear notifications at the transport invocation boundary.</summary>
/// <remarks>
/// OmniSharp 0.19.9 exposes <c>PublishDiagnostics</c> as a void notification method. The publisher
/// therefore guarantees ordered invocation into OmniSharp, not acknowledgement that bytes have
/// reached the client. A newer result or clear is queued behind any invocation already in flight;
/// it cannot overtake it.
/// </remarks>
public sealed class DiagnosticsPublisher : IAsyncDisposable
{
    private readonly DocumentStore _documents;
    private readonly Func<PublishDiagnosticsParams, CancellationToken, Task> _send;
    private readonly Channel<PublicationOperation> _operations = Channel.CreateUnbounded<PublicationOperation>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly object _queueGate = new();
    private readonly Dictionary<string, HashSet<string>> _publishedFor = new(StringComparer.Ordinal);
    private readonly Task _worker;
    private bool _disposed;

    public DiagnosticsPublisher(ILanguageServerFacade server, DocumentStore documents)
        : this(documents, CreateTransport(server))
    {
    }

    /// <summary>Asynchronous transport seam for deterministic publication-order tests.</summary>
    internal DiagnosticsPublisher(
        DocumentStore documents,
        Func<PublishDiagnosticsParams, CancellationToken, Task> send)
    {
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _send = send ?? throw new ArgumentNullException(nameof(send));
        _worker = Task.Run(ProcessQueueAsync);
    }

    public Task PublishAsync(AnalysisResult result, CancellationToken cancellationToken) =>
        EnqueueAsync(token => PublishCoreAsync(result, token), cancellationToken);

    /// <summary>Queues clears after earlier publications on the same transport.</summary>
    public Task ClearAsync(TextDocumentState document) =>
        EnqueueAsync(token => ClearCoreAsync(document, token), CancellationToken.None);

    private static Func<PublishDiagnosticsParams, CancellationToken, Task> CreateTransport(
        ILanguageServerFacade server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return (parameters, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            // OmniSharp's public notification API returns void, so only invocation order is awaitable here.
            server.TextDocument.PublishDiagnostics(parameters);
            return Task.CompletedTask;
        };
    }

    private Task EnqueueAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_queueGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_operations.Writer.TryWrite(new PublicationOperation(operation, completion, cancellationToken)))
                throw new InvalidOperationException("The diagnostics publication queue is closed.");
        }

        return completion.Task;
    }

    private async Task ProcessQueueAsync()
    {
        await foreach (PublicationOperation operation in _operations.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                operation.CancellationToken.ThrowIfCancellationRequested();
                await operation.Execute(operation.CancellationToken).ConfigureAwait(false);
                operation.Completion.TrySetResult();
            }
            catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
            {
                operation.Completion.TrySetCanceled(operation.CancellationToken);
            }
            catch (Exception exception)
            {
                ServerLog.Error($"diagnostics publication failed: {exception}");
                operation.Completion.TrySetException(exception);
            }
        }
    }

    private async Task PublishCoreAsync(AnalysisResult result, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(_documents.TryGet(result.Document.Uri), result.Document))
            return;

        HashSet<string> visible = _publishedFor.TryGetValue(result.Document.Uri, out HashSet<string>? previous)
            ? new HashSet<string>(previous, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> published = new(StringComparer.Ordinal);

        foreach ((string filePath, IReadOnlyList<FrogletDiagnostic> diagnostics) in result.DiagnosticsByFile)
        {
            cancellationToken.ThrowIfCancellationRequested();

            TextCoordinates? coordinates = CoordinatesFor(filePath, result.Document);
            if (coordinates is null)
            {
                ServerLog.Warning(
                    $"{diagnostics.Count} diagnostic(s) for '{filePath}', whose text cannot be read; " +
                    "they are not shown");
                continue;
            }

            // Echo the exact source URI. Imported-file diagnostics use their own URI and have no
            // version because this analysis has no authoritative imported-buffer version.
            bool isAnalysedDocument = string.Equals(filePath, result.Document.FilePath, StringComparison.Ordinal);
            string uri = isAnalysedDocument ? result.Document.Uri : ToUri(filePath);
            await SendAsync(uri, diagnostics, coordinates, result.Document.Version, isAnalysedDocument,
                cancellationToken).ConfigureAwait(false);

            if (diagnostics.Count > 0)
            {
                visible.Add(uri);
                published.Add(uri);
            }
            else
            {
                visible.Remove(uri);
            }
            StoreVisible(result.Document.Uri, visible);
            cancellationToken.ThrowIfCancellationRequested();
        }

        foreach (string uri in visible.Where(uri => !published.Contains(uri) && uri != result.Document.Uri).ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SendEmptyAsync(uri, cancellationToken).ConfigureAwait(false);
            visible.Remove(uri);
            StoreVisible(result.Document.Uri, visible);
        }

        StoreVisible(result.Document.Uri, published);
    }

    private async Task ClearCoreAsync(TextDocumentState document, CancellationToken cancellationToken)
    {
        HashSet<string> uris = _publishedFor.TryGetValue(document.Uri, out HashSet<string>? previous)
            ? new HashSet<string>(previous, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        uris.Add(document.Uri);

        foreach (string uri in uris)
            await SendEmptyAsync(uri, cancellationToken).ConfigureAwait(false);

        _publishedFor.Remove(document.Uri);
    }

    private async Task SendAsync(
        string uri,
        IReadOnlyList<FrogletDiagnostic> diagnostics,
        TextCoordinates coordinates,
        int version,
        bool isAnalysedDocument,
        CancellationToken cancellationToken)
    {
        List<LspDiagnostic> translated = diagnostics
            .Select(diagnostic => DiagnosticTranslator.Translate(diagnostic, coordinates))
            .ToList();

        await _send(new PublishDiagnosticsParams
        {
            Uri = DocumentUri.Parse(uri),
            Version = isAnalysedDocument ? version : null,
            Diagnostics = new Container<LspDiagnostic>(translated),
        }, cancellationToken).ConfigureAwait(false);
    }

    private Task SendEmptyAsync(string uri, CancellationToken cancellationToken) =>
        _send(new PublishDiagnosticsParams
        {
            Uri = DocumentUri.Parse(uri),
            Diagnostics = new Container<LspDiagnostic>(),
        }, cancellationToken);

    private void StoreVisible(string documentUri, HashSet<string> visible)
    {
        if (visible.Count == 0)
            _publishedFor.Remove(documentUri);
        else
            _publishedFor[documentUri] = new HashSet<string>(visible, StringComparer.Ordinal);
    }

    private TextCoordinates? CoordinatesFor(string filePath, TextDocumentState document)
    {
        if (SameFilePath(filePath, document.FilePath))
            return document.Coordinates;

        TextDocumentState? open = _documents.TryGetByPath(filePath);
        if (open is not null)
            return open.Coordinates;

        string? text = _documents.ReadText(filePath);
        return text is null
            ? null
            : new TextCoordinates(SourceText.From(text, filePath), _documents.Encoding);
    }

    private static bool SameFilePath(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
            return true;

        try
        {
            StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string ToUri(string filePath) => DocumentUri.FromFileSystemPath(filePath).ToString();

    public async ValueTask DisposeAsync()
    {
        lock (_queueGate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _operations.Writer.TryComplete();
        }

        // The worker is deliberately a process-lifetime actor started by this publisher.
#pragma warning disable VSTHRD003
        await _worker.ConfigureAwait(false);
#pragma warning restore VSTHRD003
    }

    private sealed record PublicationOperation(
        Func<CancellationToken, Task> Execute,
        TaskCompletionSource Completion,
        CancellationToken CancellationToken);
}
