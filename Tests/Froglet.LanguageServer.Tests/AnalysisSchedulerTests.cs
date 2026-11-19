using System.Collections.Concurrent;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Xunit;

namespace Froglet.LanguageServer.Tests;

public sealed class AnalysisSchedulerTests
{
    private static TextDocumentState Snapshot(int version) => new(
        "file:///scheduler/project.flet",
        "/scheduler/project.flet",
        "froglet",
        version,
        $"// version {version}\n",
        PositionEncoding.Utf16);

    private static AnalysisResult Result(TextDocumentState document) => new(
        document,
        new Dictionary<string, IReadOnlyList<Diagnostic>>
        {
            [document.FilePath] = Array.Empty<Diagnostic>(),
        },
        FletSyntaxAnalysis.Parse(document.Content, document.FilePath).SyntaxTree,
        TimeSpan.FromMilliseconds(1));

    [Fact]
    public async Task Rapid_edits_keep_one_in_flight_analysis_and_only_the_latest_pending_snapshot()
    {
        TaskCompletionSource versionOneStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseVersionOne = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource latestPublished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<int> startedVersions = new();
        ConcurrentQueue<int> publishedVersions = new();
        int activeAnalyses = 0;
        int maxActiveAnalyses = 0;

        async Task<AnalysisResult> Analyze(TextDocumentState document, CancellationToken _)
        {
            int active = Interlocked.Increment(ref activeAnalyses);
            UpdateMaximum(ref maxActiveAnalyses, active);
            startedVersions.Enqueue(document.Version);
            try
            {
                if (document.Version == 1)
                {
                    versionOneStarted.TrySetResult();
                    await releaseVersionOne.Task;
                }

                return Result(document);
            }
            finally
            {
                Interlocked.Decrement(ref activeAnalyses);
            }
        }

        Task Publish(AnalysisResult result, CancellationToken _)
        {
            publishedVersions.Enqueue(result.Document.Version);
            if (result.Document.Version == 100)
                latestPublished.TrySetResult();
            return Task.CompletedTask;
        }

        await using AnalysisScheduler scheduler = new(
            Analyze,
            new AnalysisStatistics(),
            Publish,
            debounce: TimeSpan.Zero);

        try
        {
            scheduler.Schedule(Snapshot(1));
            await versionOneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            for (int version = 2; version <= 100; version++)
                scheduler.Schedule(Snapshot(version));

            Assert.Equal([1], startedVersions.ToArray());
            releaseVersionOne.TrySetResult();

            await latestPublished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await scheduler.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseVersionOne.TrySetResult();
        }

        Assert.Equal([1, 100], startedVersions.ToArray());
        Assert.Equal([100], publishedVersions.ToArray());
        Assert.Equal(1, maxActiveAnalyses);
    }

    [Fact]
    public async Task Throwing_cancellation_callbacks_are_logged_without_orphaning_the_new_worker()
    {
        TaskCompletionSource versionOneStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseVersionOne = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource versionTwoPublished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<int> publishedVersions = new();

        async Task<AnalysisResult> Analyze(TextDocumentState document, CancellationToken cancellationToken)
        {
            if (document.Version == 1)
            {
                using CancellationTokenRegistration registration = cancellationToken.Register(
                    static () => throw new InvalidOperationException("test cancellation callback failure"));
                versionOneStarted.TrySetResult();
                await releaseVersionOne.Task;
            }

            return Result(document);
        }

        Task Publish(AnalysisResult result, CancellationToken _)
        {
            publishedVersions.Enqueue(result.Document.Version);
            if (result.Document.Version == 2)
                versionTwoPublished.TrySetResult();
            return Task.CompletedTask;
        }

        await using AnalysisScheduler scheduler = new(
            Analyze,
            new AnalysisStatistics(),
            Publish,
            debounce: TimeSpan.Zero);

        try
        {
            scheduler.Schedule(Snapshot(1));
            await versionOneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.Schedule(Snapshot(2));
            releaseVersionOne.TrySetResult();

            await versionTwoPublished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await scheduler.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseVersionOne.TrySetResult();
        }

        Assert.Equal([2], publishedVersions.ToArray());
    }

    [Fact]
    public async Task Disposal_waits_for_an_in_flight_analysis_even_when_a_cancellation_callback_throws()
    {
        TaskCompletionSource analysisStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseAnalysis = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<int> publishedVersions = new();

        async Task<AnalysisResult> Analyze(TextDocumentState document, CancellationToken cancellationToken)
        {
            using CancellationTokenRegistration registration = cancellationToken.Register(
                static () => throw new InvalidOperationException("disposal cancellation callback failure"));
            analysisStarted.TrySetResult();
            await releaseAnalysis.Task;
            return Result(document);
        }

        Task Publish(AnalysisResult result, CancellationToken _)
        {
            publishedVersions.Enqueue(result.Document.Version);
            return Task.CompletedTask;
        }

        AnalysisScheduler scheduler = new(
            Analyze,
            new AnalysisStatistics(),
            Publish,
            debounce: TimeSpan.Zero);
        Task? disposal = null;

        try
        {
            scheduler.Schedule(Snapshot(9));
            await analysisStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            disposal = scheduler.DisposeAsync().AsTask();
            Assert.False(disposal.IsCompleted);
            releaseAnalysis.TrySetResult();
            await disposal.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseAnalysis.TrySetResult();
            if (disposal is not null)
                await disposal.WaitAsync(TimeSpan.FromSeconds(5));
            else
                await scheduler.DisposeAsync();
        }

        Assert.Empty(publishedVersions);
    }

    [Fact]
    public async Task Reopen_with_the_same_version_reuses_the_existing_per_URI_worker()
    {
        const string uri = "file:///scheduler/reopened.flet";
        const string path = "/scheduler/reopened.flet";
        TextDocumentState beforeClose = new(uri, path, "froglet", 1, "print(ancien_nom)\n", PositionEncoding.Utf16);
        TextDocumentState afterReopen = new(uri, path, "froglet", 1, "print(nouveau_nom)\n", PositionEncoding.Utf16);
        TaskCompletionSource oldAnalysisStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseOldAnalysis = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource reopenedPublished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<string> analyzedContents = new();
        ConcurrentQueue<string> publishedContents = new();
        int activeAnalyses = 0;
        int maxActiveAnalyses = 0;

        async Task<AnalysisResult> Analyze(TextDocumentState document, CancellationToken _)
        {
            int active = Interlocked.Increment(ref activeAnalyses);
            UpdateMaximum(ref maxActiveAnalyses, active);
            analyzedContents.Enqueue(document.Content);
            try
            {
                if (document.Content == beforeClose.Content)
                {
                    oldAnalysisStarted.TrySetResult();
                    await releaseOldAnalysis.Task;
                }

                return Result(document);
            }
            finally
            {
                Interlocked.Decrement(ref activeAnalyses);
            }
        }

        Task Publish(AnalysisResult result, CancellationToken _)
        {
            publishedContents.Enqueue(result.Document.Content);
            if (result.Document.Content == afterReopen.Content)
                reopenedPublished.TrySetResult();
            return Task.CompletedTask;
        }

        await using AnalysisScheduler scheduler = new(
            Analyze,
            new AnalysisStatistics(),
            Publish,
            debounce: TimeSpan.Zero);

        try
        {
            scheduler.Schedule(beforeClose);
            await oldAnalysisStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.Cancel(uri);
            scheduler.Schedule(afterReopen);
            Assert.Single(analyzedContents);

            releaseOldAnalysis.TrySetResult();
            await reopenedPublished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await scheduler.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseOldAnalysis.TrySetResult();
        }

        Assert.Equal([beforeClose.Content, afterReopen.Content], analyzedContents.ToArray());
        Assert.Equal([afterReopen.Content], publishedContents.ToArray());
        Assert.Equal(1, maxActiveAnalyses);
    }

    [Fact]
    public async Task Closing_a_document_cancels_an_analysis_already_in_flight()
    {
        TaskCompletionSource analysisStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseAnalysis = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<int> publishedVersions = new();

        async Task<AnalysisResult> Analyze(TextDocumentState document, CancellationToken _)
        {
            analysisStarted.TrySetResult();
            await releaseAnalysis.Task;
            return Result(document);
        }

        Task Publish(AnalysisResult result, CancellationToken _)
        {
            publishedVersions.Enqueue(result.Document.Version);
            return Task.CompletedTask;
        }

        await using AnalysisScheduler scheduler = new(
            Analyze,
            new AnalysisStatistics(),
            Publish,
            debounce: TimeSpan.Zero);

        try
        {
            scheduler.Schedule(Snapshot(4));
            await analysisStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.Cancel(Snapshot(4).Uri);
            releaseAnalysis.TrySetResult();
            await scheduler.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseAnalysis.TrySetResult();
        }

        Assert.Empty(publishedVersions);
    }

    private static void UpdateMaximum(ref int maximum, int value)
    {
        int observed;
        do
        {
            observed = Volatile.Read(ref maximum);
            if (value <= observed)
                return;
        }
        while (Interlocked.CompareExchange(ref maximum, value, observed) != observed);
    }
}
