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
    public async Task A_newer_version_cancels_publication_of_an_analysis_already_in_flight()
    {
        TaskCompletionSource versionOneStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseVersionOne = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource versionTwoPublished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<int> publishedVersions = new();
        AnalysisStatistics statistics = new();

        async Task<AnalysisResult> Analyze(TextDocumentState document, CancellationToken _)
        {
            if (document.Version == 1)
            {
                versionOneStarted.TrySetResult();
                // Deliberately finish after cancellation to verify the scheduler's final
                // publication guard, not just cooperation inside an analyzer.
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
            statistics,
            Publish,
            debounce: TimeSpan.Zero);

        scheduler.Schedule(Snapshot(1));
        await versionOneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scheduler.Schedule(Snapshot(2));

        try
        {
            await versionTwoPublished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(releaseVersionOne.Task.IsCompleted);
        }
        finally
        {
            releaseVersionOne.TrySetResult();
        }

        await scheduler.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([2], publishedVersions.ToArray());
        Assert.Equal(1, statistics.TryGet(Snapshot(2).Uri)?.Runs);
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

        scheduler.Schedule(Snapshot(4));
        await analysisStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scheduler.Cancel(Snapshot(4).Uri);
        releaseAnalysis.TrySetResult();

        await scheduler.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(publishedVersions);
    }
}
