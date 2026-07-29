using System.Collections.Concurrent;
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
    private readonly FrogletAnalyzer _analyzer;
    private readonly AnalysisStatistics _statistics;
    private readonly Func<AnalysisResult, CancellationToken, Task> _publish;
    private readonly TimeSpan _debounce;
    private readonly ConcurrentDictionary<string, PendingAnalysis> _pending = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _disposal = new();

    public AnalysisScheduler(
        FrogletAnalyzer analyzer,
        AnalysisStatistics statistics,
        Func<AnalysisResult, CancellationToken, Task> publish,
        TimeSpan? debounce = null)
    {
        _analyzer = analyzer;
        _statistics = statistics;
        _publish = publish;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(150);
    }

    /// <summary>Requests an analysis of a snapshot, superseding any pending one for that document.</summary>
    public void Schedule(TextDocumentState document)
    {
        CancellationTokenSource cancellation = CancellationTokenSource
            .CreateLinkedTokenSource(_disposal.Token);

        PendingAnalysis analysis = new(cancellation, RunAsync(document, cancellation.Token));

        if (_pending.TryGetValue(document.Uri, out PendingAnalysis? previous))
            previous.Cancel();

        _pending[document.Uri] = analysis;
    }

    /// <summary>Cancels the pending analysis of a document, if any — used when it closes.</summary>
    public void Cancel(string uri)
    {
        if (_pending.TryRemove(uri, out PendingAnalysis? pending))
            pending.Cancel();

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
            Task[] running = _pending.Values.Select(pending => pending.Task).ToArray();
            if (running.Length == 0)
                return;

            await Task.WhenAll(running.Select(SwallowAsync));

            if (running.Length == _pending.Count)
                return;
        }
    }

    private async Task RunAsync(TextDocumentState document, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_debounce, cancellationToken);

            AnalysisResult result = await Task.Run(
                () => _analyzer.Analyze(document, cancellationToken), cancellationToken);

            _statistics.Record(document.Uri, result.Duration);
            ServerLog.Debug(
                $"analysed {Path.GetFileName(document.FilePath)} v{document.Version} in " +
                $"{result.Duration.TotalMilliseconds:F1} ms");

            cancellationToken.ThrowIfCancellationRequested();
            await _publish(result, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke, which is the normal case while typing.
        }
        catch (Exception exception)
        {
            ServerLog.Error($"publishing diagnostics for {document.FilePath} failed: {exception}");
        }
    }

    // VSTHRD003 is precisely what this method is for: waiting on analyses started elsewhere.
    // There is no synchronisation context to deadlock against — the server runs on the thread
    // pool — and the alternative is not being able to wait for idle at all.
#pragma warning disable VSTHRD003
    private static async Task SwallowAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception exception) when (exception is OperationCanceledException)
        {
            // Expected.
        }
    }
#pragma warning restore VSTHRD003

    public async ValueTask DisposeAsync()
    {
        await _disposal.CancelAsync();
        await WaitForIdleAsync();

        foreach (PendingAnalysis pending in _pending.Values)
            pending.Dispose();

        _pending.Clear();
        _disposal.Dispose();
    }

    private sealed class PendingAnalysis(CancellationTokenSource cancellation, Task task) : IDisposable
    {
        public Task Task { get; } = task;

        public void Cancel()
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already finished and cleaned up.
            }
        }

        public void Dispose() => cancellation.Dispose();
    }
}
