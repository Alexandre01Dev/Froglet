namespace Froglet.LanguageServer.Documents;

/// <summary>
/// The seam between "a buffer changed" and "something reacts to it".
/// </summary>
/// <remarks>
/// It exists because of an ordering constraint: the sync handler is constructed while the
/// server is being built, but anything that pushes notifications back to the client needs the
/// finished server instance. The broker is set up first and wired afterwards.
/// </remarks>
public sealed class DocumentChangeBroker
{
    /// <summary>Invoked after every accepted <c>didOpen</c> or <c>didChange</c>.</summary>
    public Func<TextDocumentState, CancellationToken, Task>? Changed { get; set; }

    /// <summary>Invoked after a <c>didClose</c>, with the snapshot that was dropped.</summary>
    public Func<TextDocumentState, CancellationToken, Task>? Closed { get; set; }

    public Task NotifyChangedAsync(TextDocumentState state, CancellationToken cancellationToken)
    {
        Func<TextDocumentState, CancellationToken, Task>? handler = Changed;
        return handler is null ? Task.CompletedTask : handler(state, cancellationToken);
    }

    public Task NotifyClosedAsync(TextDocumentState state, CancellationToken cancellationToken)
    {
        Func<TextDocumentState, CancellationToken, Task>? handler = Closed;
        return handler is null ? Task.CompletedTask : handler(state, cancellationToken);
    }
}
