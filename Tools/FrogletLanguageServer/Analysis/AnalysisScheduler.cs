using Froglet.LanguageServer.Documents;

namespace Froglet.LanguageServer.Analysis;

/// <summary>
/// Debounces and serializes analysis per document, retaining only the newest pending snapshot.
/// </summary>
/// <remarks>
/// A Froglet compilation already in progress cannot be interrupted. One worker per URI bounds
/// work under rapid edits: the active result is discarded after cancellation and only the latest
/// queued snapshot is analysed next. Different documents remain independent.
/// </remarks>
public sealed class AnalysisScheduler : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Func<TextDocumentState, CancellationToken, Task<AnalysisResult>> _analyze;
    private readonly AnalysisStatistics _statistics;
    private readonly Func<AnalysisResult, CancellationToken, Task> _publish;
    private readonly TimeSpan _debounce;
    private readonly Dictionary<string, DocumentWork> _workByUri = new(StringComparer.Ordinal);
    private readonly HashSet<DocumentWork> _active = [];
    private readonly CancellationTokenSource _disposal = new();
    private bool _disposed;

    public AnalysisScheduler(
        FrogletAnalyzer analyzer,
        AnalysisStatistics statistics,
        Func<AnalysisResult, CancellationToken, Task> publish,
        TimeSpan? debounce = null)
        : this(
            (document, cancellationToken) =>
                Task.Run(() => analyzer.Analyze(document, cancellationToken), cancellationToken),
            statistics,
            publish,
            debounce)
    {
    }

    /// <summary>Analyses each document with the analyzer its registered language names.</summary>
    public AnalysisScheduler(
        LanguageAnalyzers languages,
        AnalysisStatistics statistics,
        Func<AnalysisResult, CancellationToken, Task> publish,
        TimeSpan? debounce = null)
        : this(
            (document, cancellationToken) =>
                Task.Run(() => languages.Analyze(document, cancellationToken), cancellationToken),
            statistics,
            publish,
            debounce)
    {
    }

    /// <summary>Test seam for a controlled asynchronous analysis operation.</summary>
    internal AnalysisScheduler(
        Func<TextDocumentState, CancellationToken, Task<AnalysisResult>> analyze,
        AnalysisStatistics statistics,
        Func<AnalysisResult, CancellationToken, Task> publish,
        TimeSpan? debounce = null)
    {
        _analyze = analyze ?? throw new ArgumentNullException(nameof(analyze));
        _statistics = statistics ?? throw new ArgumentNullException(nameof(statistics));
        _publish = publish ?? throw new ArgumentNullException(nameof(publish));
        _debounce = debounce ?? TimeSpan.FromMilliseconds(150);
    }

    /// <summary>Replaces the pending snapshot and cancels any current analysis for the URI.</summary>
    public void Schedule(TextDocumentState document)
    {
        ArgumentNullException.ThrowIfNull(document);

        DocumentWork work;
        CancellationTokenSource? cancellation;
        bool startWorker = false;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_workByUri.TryGetValue(document.Uri, out work!))
            {
                work.Closed = false;
                work.Latest = document;
                cancellation = work.CurrentCancellation;
            }
            else
            {
                work = new DocumentWork(document);
                _workByUri.Add(document.Uri, work);
                _active.Add(work);
                cancellation = null;
                startWorker = true;
            }
        }

        if (cancellation is not null)
            CancelSafely(cancellation, document.Uri, "superseded by a newer snapshot");

        if (startWorker)
            // Always started: the worker is what retires the document from _active, cancelled or not.
            _ = Task.Run(() => ProcessDocumentAsync(work), CancellationToken.None);
    }

    /// <summary>Cancels a document's worker, typically after <c>didClose</c>.</summary>
    public void Cancel(string uri)
    {
        DocumentWork? work;
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            if (!_workByUri.TryGetValue(uri, out work))
            {
                cancellation = null;
            }
            else
            {
                work.Closed = true;
                work.Latest = null;
                cancellation = work.CurrentCancellation;
            }
        }

        if (cancellation is not null)
            CancelSafely(cancellation, uri, "document closed");

        _statistics.Forget(uri);
    }

    /// <summary>Waits for the currently active per-document workers; intended for tests and shutdown.</summary>
    public async Task WaitForIdleAsync()
    {
        while (true)
        {
            Task[] running;
            lock (_gate)
            {
                running = _active.Select(work => work.Completion).ToArray();
                if (running.Length == 0)
                    return;
            }

            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    private async Task ProcessDocumentAsync(DocumentWork work)
    {
        try
        {
            while (true)
            {
                TextDocumentState document;
                CancellationTokenSource cancellation;
                lock (_gate)
                {
                    if (work.Closed || work.Latest is null)
                    {
                        FinishWorkLocked(work);
                        return;
                    }

                    document = work.Latest;
                    work.Latest = null;
                    cancellation = CancellationTokenSource.CreateLinkedTokenSource(_disposal.Token);
                    work.CurrentCancellation = cancellation;
                }

                try
                {
                    await Task.Delay(_debounce, cancellation.Token).ConfigureAwait(false);

                    AnalysisResult result = await _analyze(document, cancellation.Token).ConfigureAwait(false);
                    cancellation.Token.ThrowIfCancellationRequested();

                    lock (_gate)
                    {
                        if (work.Closed || work.Latest is not null ||
                            !_workByUri.TryGetValue(document.Uri, out DocumentWork? current) ||
                            !ReferenceEquals(current, work))
                        {
                            continue;
                        }
                    }

                    _statistics.Record(document.Uri, result.Duration);
                    ServerLog.Debug(
                        $"analysed {Path.GetFileName(document.FilePath)} v{document.Version} in " +
                        $"{result.Duration.TotalMilliseconds:F1} ms");

                    await _publish(result, cancellation.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // A newer snapshot or didClose made this result obsolete.
                }
                catch (Exception exception)
                {
                    ServerLog.Error($"analysis or publication for {document.FilePath} failed: {exception}");
                }
                finally
                {
                    cancellation.Dispose();
                    lock (_gate)
                    {
                        if (ReferenceEquals(work.CurrentCancellation, cancellation))
                            work.CurrentCancellation = null;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            ServerLog.Error($"analysis worker for {work.Uri} failed: {exception}");
        }
        finally
        {
            lock (_gate)
            {
                FinishWorkLocked(work);
            }
        }
    }

    private void FinishWorkLocked(DocumentWork work)
    {
        if (_workByUri.TryGetValue(work.Uri, out DocumentWork? current) && ReferenceEquals(current, work))
            _workByUri.Remove(work.Uri);

        _active.Remove(work);
        work.Complete();
    }

    private static void CancelSafely(CancellationTokenSource cancellation, string uri, string reason)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (AggregateException exception)
        {
            // Cancellation is cooperative, but callback failures must not strand the worker or
            // prevent a newer snapshot from being scheduled.
            ServerLog.Error($"cancellation callbacks for {uri} failed while {reason}: {exception}");
        }
        catch (ObjectDisposedException exception)
        {
            // The worker completed between the state transition and cancellation.
            ServerLog.Debug($"cancellation source for {uri} was already disposed: {exception.Message}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        DocumentWork[] active;
        CancellationTokenSource[] cancellations;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            active = _active.ToArray();
            cancellations = active
                .Select(work => work.CurrentCancellation)
                .Where(source => source is not null)
                .Cast<CancellationTokenSource>()
                .ToArray();

            foreach (DocumentWork work in active)
            {
                work.Closed = true;
                work.Latest = null;
            }

            _workByUri.Clear();
        }

        try
        {
            try
            {
                await _disposal.CancelAsync().ConfigureAwait(false);
            }
            catch (AggregateException exception)
            {
                ServerLog.Error($"scheduler disposal cancellation callbacks failed: {exception}");
            }

            foreach (CancellationTokenSource cancellation in cancellations)
                CancelSafely(cancellation, "<scheduler>", "scheduler disposal");

            await WaitForIdleAsync().ConfigureAwait(false);
        }
        finally
        {
            _disposal.Dispose();
        }
    }

    private sealed class DocumentWork(string uri, TextDocumentState latest)
    {
        private readonly TaskCompletionSource _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DocumentWork(TextDocumentState latest) : this(latest.Uri, latest)
        {
        }

        public string Uri { get; } = uri;
        public TextDocumentState? Latest { get; set; } = latest;
        public CancellationTokenSource? CurrentCancellation { get; set; }
        public bool Closed { get; set; }
        public Task Completion => _completion.Task;

        public void Complete() => _completion.TrySetResult();
    }
}
