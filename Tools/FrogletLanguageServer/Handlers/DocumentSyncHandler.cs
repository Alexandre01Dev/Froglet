using Froglet.LanguageServer.Documents;
using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;

namespace Froglet.LanguageServer.Handlers;

/// <summary>
/// Keeps <see cref="DocumentStore"/> in step with the client's buffers.
/// </summary>
/// <remarks>
/// Full-content synchronisation on purpose: it is obviously correct, and the prompt's own
/// order of business is to measure before optimising. Incremental sync becomes worth its
/// extra failure modes only if a measurement says so.
/// </remarks>
public sealed class DocumentSyncHandler : TextDocumentSyncHandlerBase
{
    private readonly DocumentStore _documents;
    private readonly DocumentChangeBroker _broker;

    public DocumentSyncHandler(DocumentStore documents, DocumentChangeBroker broker)
    {
        _documents = documents;
        _broker = broker;
    }

    /// <summary>
    /// Documents this server claims: every file name of the language registry whose analyzer is not <c>none</c>
    /// (Editors/Languages, plus the configured and workspace packages), read when a client registers.
    /// </summary>
    public static TextDocumentSelector Selector
    {
        get
        {
            IReadOnlyList<string> patterns = Registry.ServedLanguages.Registry.DocumentPatterns();
            // Without a registry (a build that lost its languages folder) the server still claims Froglet.
            if (patterns.Count == 0)
                patterns = ["**/*.flet", "**/*.fleti"];
            // A project in a subfolder can introduce a suffix after registration.
            return new TextDocumentSelector(patterns.Select(pattern => new TextDocumentFilter { Pattern = pattern })
                .Append(new TextDocumentFilter { Language = "froglet-workbench", Scheme = "file" }));
        }
    }

    public override TextDocumentAttributes GetTextDocumentAttributes(DocumentUri uri)
    {
        Registry.ResolvedLanguage? language = Registry.ServedLanguages.Registry.Resolve(uri.GetFileSystemPath());
        return new(uri, language?.Entry.Id ?? FrogletServerInfo.LanguageId);
    }

    public override async Task<Unit> Handle(DidOpenTextDocumentParams request, CancellationToken cancellationToken)
    {
        TextDocumentItem item = request.TextDocument;
        TextDocumentState state = _documents.Open(
            item.Uri.ToString(),
            item.Uri.GetFileSystemPath(),
            item.LanguageId,
            item.Version ?? 0,
            item.Text);

        ServerLog.Debug($"didOpen {state.FilePath} v{state.Version} ({state.Content.Length} units)");
        await _broker.NotifyOpenedAsync(state, cancellationToken);
        return Unit.Value;
    }

    public override async Task<Unit> Handle(DidChangeTextDocumentParams request, CancellationToken cancellationToken)
    {
        // Full synchronisation: the last change carries the whole document.
        TextDocumentContentChangeEvent? change = request.ContentChanges.LastOrDefault();
        if (change is null)
            return Unit.Value;

        string uri = request.TextDocument.Uri.ToString();
        TextDocumentState? state = _documents.Replace(uri, request.TextDocument.Version ?? 0, change.Text);

        if (state is null)
        {
            TextDocumentState? current = _documents.TryGet(uri);
            if (current is null)
            {
                // A change for a document we never saw opened. Racing a close is the benign case;
                // logging it is how we would notice a client that skips didOpen.
                ServerLog.Warning($"didChange for a document that is not open: {uri}");
            }
            else
            {
                ServerLog.Warning(
                    $"ignored stale didChange for {uri} v{request.TextDocument.Version}; " +
                    $"the current buffer is v{current.Version}");
            }

            return Unit.Value;
        }

        ServerLog.Trace($"didChange {state.FilePath} v{state.Version} ({state.Content.Length} units)");
        await _broker.NotifyChangedAsync(state, cancellationToken);
        return Unit.Value;
    }

    public override Task<Unit> Handle(DidSaveTextDocumentParams request, CancellationToken cancellationToken)
    {
        // Nothing to do: the buffer already held the truth before the save, and still does.
        ServerLog.Trace($"didSave {request.TextDocument.Uri}");
        return Unit.Task;
    }

    public override async Task<Unit> Handle(DidCloseTextDocumentParams request, CancellationToken cancellationToken)
    {
        string uri = request.TextDocument.Uri.ToString();
        TextDocumentState? closed = _documents.Close(uri);
        ServerLog.Debug($"didClose {uri}");

        if (closed is not null)
            await _broker.NotifyClosedAsync(closed, cancellationToken);

        return Unit.Value;
    }

    protected override TextDocumentSyncRegistrationOptions CreateRegistrationOptions(
        TextSynchronizationCapability capability,
        ClientCapabilities clientCapabilities) =>
        new()
        {
            DocumentSelector = Selector,
            Change = TextDocumentSyncKind.Full,
            Save = new SaveOptions { IncludeText = false },
        };
}
