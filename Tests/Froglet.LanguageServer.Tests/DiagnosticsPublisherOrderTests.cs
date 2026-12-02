using System.Collections.Concurrent;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Tests;

public sealed class DiagnosticsPublisherOrderTests
{
    private sealed record SentNotification(string Uri, int? Version, int DiagnosticCount);

    private static TextDocumentState OpenDocument(DocumentStore documents, string name, int version, string text)
    {
        string path = Path.GetFullPath(Path.Combine(Harness.TempPaths.Root, $"publisher-{name}.flet"));
        string uri = DocumentUri.FromFileSystemPath(path).ToString();
        return documents.Open(uri, path, "froglet", version, text);
    }

    private static AnalysisResult Result(TextDocumentState source, string importedPath) => new(
        source,
        new Dictionary<string, IReadOnlyList<FrogletDiagnostic>>(StringComparer.Ordinal)
        {
            [source.FilePath] = [DiagnosticFor(source.FilePath, "source")],
            [importedPath] = [DiagnosticFor(importedPath, "import")],
        },
        FletSyntaxAnalysis.Parse(source.Content, source.FilePath).SyntaxTree,
        TimeSpan.FromMilliseconds(1));

    private static FrogletDiagnostic DiagnosticFor(string path, string name) => new(
        "FLET1202",
        $"Undefined name '{name}'.",
        path,
        new TextSpan(0, 1),
        new TextPosition(1, 1));

    private static SentNotification Observe(PublishDiagnosticsParams parameters) => new(
        parameters.Uri.ToString(),
        parameters.Version,
        parameters.Diagnostics.Count());

    [Fact]
    public async Task A_newer_result_cannot_overtake_a_v1_publication_blocked_at_the_transport_boundary()
    {
        DocumentStore documents = new();
        TextDocumentState v1 = OpenDocument(documents, "ordered-source", 1, "x\n");
        TextDocumentState imported = OpenDocument(documents, "ordered-import", 4, "y\n");
        TaskCompletionSource v1ReachedBoundary = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseV1 = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<SentNotification> sent = new();
        int firstBoundary = 0;

        async Task SendAsync(PublishDiagnosticsParams parameters, CancellationToken _)
        {
            if (parameters.Version == 1 && parameters.Uri.ToString() == v1.Uri
                && Interlocked.Exchange(ref firstBoundary, 1) == 0)
            {
                v1ReachedBoundary.TrySetResult();
                // Simulate an asynchronous transport that entered a send before its observable boundary.
                await releaseV1.Task;
            }

            sent.Enqueue(Observe(parameters));
        }

        await using DiagnosticsPublisher publisher = new(documents, SendAsync);
        using CancellationTokenSource v1Cancellation = new();
        Task v1Publication = publisher.PublishAsync(Result(v1, imported.FilePath), v1Cancellation.Token);

        try
        {
            await v1ReachedBoundary.Task.WaitAsync(TimeSpan.FromSeconds(5));
            TextDocumentState v2 = documents.Replace(v1.Uri, 2, "xx\n")!;
            Task v2Publication = publisher.PublishAsync(Result(v2, imported.FilePath), CancellationToken.None);
            await v1Cancellation.CancelAsync();

            Assert.Empty(sent);
            Assert.False(v2Publication.IsCompleted);
            releaseV1.TrySetResult();

            // This task is completed by the publisher actor under the test barrier above.
#pragma warning disable VSTHRD003
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await v1Publication);
#pragma warning restore VSTHRD003
            await v2Publication.WaitAsync(TimeSpan.FromSeconds(5));

            SentNotification[] notifications = sent.ToArray();
            Assert.Equal(3, notifications.Length);
            Assert.Equal(new SentNotification(v1.Uri, 1, 1), notifications[0]);
            Assert.Equal(new SentNotification(v2.Uri, 2, 1), notifications[1]);
            Assert.Equal(new SentNotification(imported.Uri, null, 1), notifications[2]);
        }
        finally
        {
            releaseV1.TrySetResult();
        }
    }

    [Fact]
    public async Task A_close_clear_cannot_be_overtaken_by_an_in_flight_imported_diagnostic()
    {
        DocumentStore documents = new();
        TextDocumentState source = OpenDocument(documents, "closing-source", 1, "x\n");
        TextDocumentState imported = OpenDocument(documents, "closing-import", 3, "y\n");
        TaskCompletionSource importedReachedBoundary = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseImported = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<SentNotification> sent = new();

        async Task SendAsync(PublishDiagnosticsParams parameters, CancellationToken _)
        {
            if (parameters.Uri.ToString() == imported.Uri && parameters.Diagnostics.Count() > 0)
            {
                importedReachedBoundary.TrySetResult();
                await releaseImported.Task;
            }

            sent.Enqueue(Observe(parameters));
        }

        await using DiagnosticsPublisher publisher = new(documents, SendAsync);
        using CancellationTokenSource analysisCancellation = new();
        Task publication = publisher.PublishAsync(Result(source, imported.FilePath), analysisCancellation.Token);

        try
        {
            await importedReachedBoundary.Task.WaitAsync(TimeSpan.FromSeconds(5));
            documents.Close(source.Uri);
            await analysisCancellation.CancelAsync();
            Task clear = publisher.ClearAsync(source);

            Assert.False(clear.IsCompleted);
            releaseImported.TrySetResult();

            // This task is completed by the publisher actor under the test barrier above.
#pragma warning disable VSTHRD003
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await publication);
#pragma warning restore VSTHRD003
            await clear.WaitAsync(TimeSpan.FromSeconds(5));

            SentNotification[] notifications = sent.ToArray();
            Assert.Equal(4, notifications.Length);
            Assert.Equal(new SentNotification(source.Uri, 1, 1), notifications[0]);
            Assert.Equal(new SentNotification(imported.Uri, null, 1), notifications[1]);

            SentNotification[] clears = notifications[2..];
            Assert.All(clears, notification =>
            {
                Assert.Null(notification.Version);
                Assert.Equal(0, notification.DiagnosticCount);
            });
            Assert.Equal(
                new[] { source.Uri, imported.Uri }.Order(StringComparer.Ordinal),
                clears.Select(notification => notification.Uri).Order(StringComparer.Ordinal));
        }
        finally
        {
            releaseImported.TrySetResult();
        }
    }
}
