namespace Froglet.LanguageServer.Documents;

/// <summary>
/// The seam between "a buffer changed" and "something reacts to it".
/// </summary>
/// <remarks>
/// The sync handler is created while the language server is being built, but diagnostic
/// publication needs the finished server instance. Notifications received before the broker is
/// attached are queued and replayed in order instead of being silently dropped.
/// </remarks>
public sealed class DocumentChangeBroker
{
    private readonly object _gate = new();
    private readonly Queue<PendingNotification> _pending = new();
    private Func<TextDocumentState, CancellationToken, Task>? _changed;
    private Func<TextDocumentState, CancellationToken, Task>? _closed;
    private Task? _pump;
    private bool _attached;

    /// <summary>Attaches the consumers and replays any earlier notifications in order.</summary>
    public void Attach(
        Func<TextDocumentState, CancellationToken, Task> changed,
        Func<TextDocumentState, CancellationToken, Task> closed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(closed);

        lock (_gate)
        {
            if (_attached)
                throw new InvalidOperationException("The document change broker is already attached.");

            _changed = changed;
            _closed = closed;
            _attached = true;
            _ = StartPumpLockedAsync();
        }
    }

    public Task NotifyChangedAsync(TextDocumentState state, CancellationToken cancellationToken) =>
        EnqueueAsync(state, isClose: false, cancellationToken);

    public Task NotifyClosedAsync(TextDocumentState state, CancellationToken cancellationToken) =>
        EnqueueAsync(state, isClose: true, cancellationToken);

    /// <summary>Waits for the currently queued notifications; intended for controlled tests.</summary>
    public async Task WaitForIdleAsync()
    {
        while (true)
        {
            Task? pump;
            lock (_gate)
            {
                pump = _pump;
                if (pump is null)
                    return;
            }

            await pump.ConfigureAwait(false);
        }
    }

    private Task EnqueueAsync(TextDocumentState state, bool isClose, CancellationToken cancellationToken)
    {
        TaskCompletionSource? completion = null;

        lock (_gate)
        {
            if (_attached)
            {
                completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _pending.Enqueue(new PendingNotification(state, isClose, cancellationToken, completion));

            if (!_attached)
                return Task.CompletedTask;

            _ = StartPumpLockedAsync();
        }

        return completion!.Task;
    }

    // Called with _gate held. Task.Run ensures consumer code never runs in the critical section.
    private Task StartPumpLockedAsync()
    {
        if (_pump is not null)
            return _pump;

        _pump = Task.Run(ProcessQueueAsync);
        return _pump;
    }

    private async Task ProcessQueueAsync()
    {
        while (true)
        {
            PendingNotification notification;
            Func<TextDocumentState, CancellationToken, Task> handler;

            lock (_gate)
            {
                if (!_attached || _pending.Count == 0)
                {
                    _pump = null;
                    return;
                }

                notification = _pending.Dequeue();
                handler = notification.IsClose ? _closed! : _changed!;
            }

            try
            {
                await handler(notification.Document, notification.CancellationToken).ConfigureAwait(false);
                notification.Completion?.TrySetResult();
            }
            catch (Exception exception)
            {
                notification.Completion?.TrySetException(exception);
                ServerLog.Error(
                    $"dispatching {(notification.IsClose ? "close" : "change")} for " +
                    $"{notification.Document.FilePath} failed: {exception}");
            }
        }
    }

    private sealed record PendingNotification(
        TextDocumentState Document,
        bool IsClose,
        CancellationToken CancellationToken,
        TaskCompletionSource? Completion);
}
