namespace Froglet.LanguageServer.Documents;

public enum DocumentChangeKind
{
    Opened,
    Changed,
    Closed,
}

/// <summary>
/// Buffers document synchronization while the server is being constructed, then delivers it in
/// order to the attached consumers.
/// </summary>
/// <remarks>
/// Full-text updates for one URI are coalesced until the pump dequeues them. Close is a boundary:
/// open/change/close/reopen remains ordered and a reopened buffer is never merged with the old
/// open lifetime. Consumers are serialized and must not await a new broker notification from
/// inside a callback; doing so would re-enter the single-reader pump.
/// </remarks>
public sealed class DocumentChangeBroker
{
    internal const int MaximumPendingEvents = 256;
    internal const int MaximumPendingUris = 128;
    internal const int MaximumPendingTextCodeUnits = 8 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly LinkedList<PendingNotification> _pending = new();
    private readonly Dictionary<string, LinkedListNode<PendingNotification>> _latestUpdateByUri =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _eventCountByUri = new(StringComparer.Ordinal);
    private Func<TextDocumentState, CancellationToken, Task>? _opened;
    private Func<TextDocumentState, CancellationToken, Task>? _changed;
    private Func<TextDocumentState, CancellationToken, Task>? _closed;
    private Task? _pump;
    private int _pendingTextCodeUnits;
    private bool _attached;

    internal int BufferedNotificationCount
    {
        get
        {
            lock (_gate)
                return _pending.Count;
        }
    }

    internal int BufferedUriCount
    {
        get
        {
            lock (_gate)
                return _eventCountByUri.Count;
        }
    }

    internal int BufferedTextCodeUnits
    {
        get
        {
            lock (_gate)
                return _pendingTextCodeUnits;
        }
    }

    /// <summary>Attaches the consumers and starts replay without waiting for the queue to drain.</summary>
    public void Attach(
        Func<TextDocumentState, CancellationToken, Task> opened,
        Func<TextDocumentState, CancellationToken, Task> changed,
        Func<TextDocumentState, CancellationToken, Task> closed)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(closed);

        lock (_gate)
        {
            if (_attached)
                throw new InvalidOperationException("The document change broker is already attached.");

            _opened = opened;
            _changed = changed;
            _closed = closed;
            _attached = true;
            _ = StartPumpLockedAsync();
        }
    }

    public Task NotifyOpenedAsync(TextDocumentState state, CancellationToken cancellationToken) =>
        EnqueueAsync(state, DocumentChangeKind.Opened, cancellationToken);

    public Task NotifyChangedAsync(TextDocumentState state, CancellationToken cancellationToken) =>
        EnqueueAsync(state, DocumentChangeKind.Changed, cancellationToken);

    public Task NotifyClosedAsync(TextDocumentState state, CancellationToken cancellationToken) =>
        EnqueueAsync(state, DocumentChangeKind.Closed, cancellationToken);

    /// <summary>Waits for the currently queued notifications; intended for controlled tests/shutdown.</summary>
    internal async Task WaitForIdleAsync()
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

    private Task EnqueueAsync(
        TextDocumentState state,
        DocumentChangeKind kind,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.Content.Length > MaximumPendingTextCodeUnits)
            return RejectAsync(state, kind, $"document text exceeds {MaximumPendingTextCodeUnits} UTF-16 code units");

        TaskCompletionSource? completion = null;
        TaskCompletionSource? supersededCompletion = null;
        string? rejection = null;

        lock (_gate)
        {
            _latestUpdateByUri.TryGetValue(state.Uri, out LinkedListNode<PendingNotification>? replacedNode);

            int resultingEvents = _pending.Count - (replacedNode is null ? 0 : 1) + 1;
            bool uriAlreadyQueued = _eventCountByUri.ContainsKey(state.Uri);
            int resultingUris = _eventCountByUri.Count + (uriAlreadyQueued ? 0 : 1);
            int resultingText = _pendingTextCodeUnits
                - (replacedNode?.Value.Document.Content.Length ?? 0)
                + state.Content.Length;

            if (resultingEvents > MaximumPendingEvents)
            {
                rejection = $"pending notification limit ({MaximumPendingEvents}) reached";
            }
            else if (resultingUris > MaximumPendingUris)
            {
                rejection = $"pending URI limit ({MaximumPendingUris}) reached";
            }
            else if (resultingText > MaximumPendingTextCodeUnits)
            {
                rejection = $"pending text limit ({MaximumPendingTextCodeUnits} UTF-16 code units) reached";
            }
            else
            {
                if (replacedNode is not null)
                {
                    supersededCompletion = replacedNode.Value.Completion;
                    RemoveNodeLocked(replacedNode);
                }

                DocumentChangeKind effectiveKind = kind switch
                {
                    DocumentChangeKind.Opened => DocumentChangeKind.Opened,
                    DocumentChangeKind.Changed when replacedNode?.Value.Kind == DocumentChangeKind.Opened
                        => DocumentChangeKind.Opened,
                    _ => kind,
                };
                completion = _attached
                    ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
                    : null;
                LinkedListNode<PendingNotification> node = _pending.AddLast(
                    new PendingNotification(state, effectiveKind, completion, cancellationToken));
                AddNodeLocked(node);

                if (effectiveKind is DocumentChangeKind.Opened or DocumentChangeKind.Changed)
                    _latestUpdateByUri[state.Uri] = node;

                if (_attached)
                    _ = StartPumpLockedAsync();
            }
        }

        supersededCompletion?.TrySetResult();

        if (rejection is not null)
            return RejectAsync(state, kind, rejection);

        return completion?.Task ?? Task.CompletedTask;
    }

    private static Task RejectAsync(TextDocumentState state, DocumentChangeKind kind, string reason)
    {
        string message = $"rejected buffered {kind} for {state.Uri}: {reason}; no notification was queued";
        ServerLog.Error(message);
        return Task.FromException(new InvalidOperationException(message));
    }

    private void AddNodeLocked(LinkedListNode<PendingNotification> node)
    {
        string uri = node.Value.Document.Uri;
        _eventCountByUri[uri] = _eventCountByUri.GetValueOrDefault(uri) + 1;
        _pendingTextCodeUnits += node.Value.Document.Content.Length;
    }

    private void RemoveNodeLocked(LinkedListNode<PendingNotification> node)
    {
        _pending.Remove(node);
        string uri = node.Value.Document.Uri;
        _pendingTextCodeUnits -= node.Value.Document.Content.Length;

        int remaining = _eventCountByUri[uri] - 1;
        if (remaining == 0)
            _eventCountByUri.Remove(uri);
        else
            _eventCountByUri[uri] = remaining;

        if (_latestUpdateByUri.TryGetValue(uri, out LinkedListNode<PendingNotification>? latest)
            && ReferenceEquals(latest, node))
        {
            _latestUpdateByUri.Remove(uri);
        }
    }

    // Called with _gate held. Consumer code only runs after the pump acquires the gate again.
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
                if (!_attached || _pending.First is null)
                {
                    _pump = null;
                    return;
                }

                LinkedListNode<PendingNotification> node = _pending.First;
                notification = node.Value;
                RemoveNodeLocked(node);
                handler = notification.Kind switch
                {
                    DocumentChangeKind.Opened => _opened!,
                    DocumentChangeKind.Changed => _changed!,
                    DocumentChangeKind.Closed => _closed!,
                    _ => throw new ArgumentOutOfRangeException(nameof(notification.Kind)),
                };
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
                    $"dispatching {notification.Kind} for {notification.Document.FilePath} failed: {exception}");
            }
        }
    }

    private sealed record PendingNotification(
        TextDocumentState Document,
        DocumentChangeKind Kind,
        TaskCompletionSource? Completion,
        CancellationToken CancellationToken);
}
