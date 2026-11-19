using Froglet.LanguageServer.Documents;

namespace Froglet.LanguageServer.Analysis;

/// <summary>
/// Turns a stream of keystrokes into at most one useful analysis at a time, per document.
/// </summary>
/// <remarks>
/// Two rules, both from the prompt's list of gaps between a batch compiler and a language
/// server. <b>Debounce</b>: typing "héros" is five changes, and analysing the first four is
/// wasted work whose results are obsolete before they arrive. <b>Cancellation</b>: an analysis
/// made irrelevant by a newer keystroke is abandoned rather than published.
/// </remarks>
public sealed class AnalysisScheduler : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Func<TextDocumentState, CancellationToken, Task<AnalysisResult>> _analyze;
    private readonly AnalysisStatistics _statistics;
    private readonly Func<AnalysisResult, CancellationToken, Task> _publish;
    private readonly TimeSpan _debounce;
    private readonly Dictionary<string, PendingAnalysis> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<PendingAnalysis> _active = [];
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

    /// <summary>Creates a scheduler with an injectable analysis operation for deterministic tests.</summary>
    public AnalysisScheduler(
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

    /// <summary>Requests an analysis of a snapshot, superseding any pending one for that document.</summary>
    public void Schedule(TextDocumentState document)
    {
        ArgumentNullException.ThrowIfNull(document);

        PendingAnalysis current;
        PendingAnalysis? previous;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            current = new PendingAnalysis(CancellationTokenSource.CreateLinkedTokenSource(_disposal.Token));
            _pending.TryGetValue(document.Uri, out previous);
            _pending[document.Uri] = current;
            _active.Add(current);
        }

        // Cancellation callbacks and the analysis/publish delegates must never run under _gate.
        previous?.Cancel();
        _ = Task.Run(() => RunAsync(document, current));
    }

    /// <summary>Cancels the pending analysis of a document, if any — used when it closes.</summary>
    public void Cancel(string uri)
    {
        PendingAnalysis? pending;
        lock (_gate)
        {
            _pending.Remove(uri, out pending);
        }

        pending?.Cancel();
        _statistics.Forget(uri);
    }

    /// <summary>
    /// Waits for every scheduled analysis to settle. Exists for tests and for shutdown; the
    /// server itself never blocks on it.
    /// </summary>
    public async Task WaitForIdleAsync()
    {
        while (true)
        {
            Task[] running;
            lock (_gate)
            {
                running = _active.Select(pending => pending.Completion).ToArray();
                if (running.Length == 0)
                    return;
            }

            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    private async Task RunAsync(TextDocumentState document, PendingAnalysis pending)
    {
        CancellationToken cancellationToken = pending.Token;
        try
        {
            await Task.Delay(_debounce, cancellationToken).ConfigureAwait(false);

            AnalysisResult result = await _analyze(document, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            _statistics.Record(document.Uri, result.Duration);
            ServerLog.Debug(
                $"analysed {Path.GetFileName(document.FilePath)} v{document.Version} in " +
                $"{result.Duration.TotalMilliseconds:F1} ms");

            await _publish(result, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke or closed; no stale result is published.
        }
        catch (Exception exception)
        {
            ServerLog.Error($"publishing diagnostics for {document.FilePath} failed: {exception}");
        }
        finally
        {
            pending.Dispose();
            lock (_gate)
            {
                if (_pending.TryGetValue(document.Uri, out PendingAnalysis? current)
                    && ReferenceEquals(current, pending))
                {
                    _pending.Remove(document.Uri);
                }

                _active.Remove(pending);
                pending.Complete();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        PendingAnalysis[] active;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            active = _active.ToArray();
        }

        await _disposal.CancelAsync().ConfigureAwait(false);
        foreach (PendingAnalysis pending in active)
            pending.Cancel();

        await WaitForIdleAsync().ConfigureAwait(false);
        _disposal.Dispose();
    }

    private sealed class PendingAnalysis(CancellationTokenSource cancellation) : IDisposable
    {
        private readonly TaskCompletionSource _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken Token { get; } = cancellation.Token;

        public Task Completion => _completion.Task;

        public void Cancel()
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The analysis finished between removal and cancellation.
            }
        }

        public void Complete() => _completion.TrySetResult();

        public void Dispose() => cancellation.Dispose();
    }
}
