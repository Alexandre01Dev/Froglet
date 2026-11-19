using Froglet.LanguageServer.Documents;
using Xunit;

namespace Froglet.LanguageServer.Tests;

public sealed class DocumentChangeBrokerTests
{
    private static TextDocumentState Snapshot(
        int version,
        string uri = "file:///broker/project.flet",
        string? text = null) =>
        new(uri, new Uri(uri).LocalPath, "froglet", version, text ?? $"// version {version}\n", PositionEncoding.Utf16);

    [Fact]
    public async Task Changes_before_attach_coalesce_without_crossing_close_reopen_boundaries()
    {
        DocumentChangeBroker broker = new();
        List<string> observed = [];

        await broker.NotifyOpenedAsync(Snapshot(1, text: "original"), CancellationToken.None);
        await broker.NotifyChangedAsync(Snapshot(2, text: "edited"), CancellationToken.None);
        Assert.Equal(1, broker.BufferedNotificationCount);

        await broker.NotifyClosedAsync(Snapshot(2, text: "edited"), CancellationToken.None);
        await broker.NotifyOpenedAsync(Snapshot(2, text: "reopened"), CancellationToken.None);

        broker.Attach(
            (document, _) =>
            {
                observed.Add($"open:{document.Version}:{document.Content}");
                return Task.CompletedTask;
            },
            (document, _) =>
            {
                observed.Add($"change:{document.Version}:{document.Content}");
                return Task.CompletedTask;
            },
            (document, _) =>
            {
                observed.Add($"close:{document.Version}");
                return Task.CompletedTask;
            });
        await broker.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["close:2", "open:2:reopened"], observed);
    }

    [Fact]
    public async Task Changes_during_and_after_attach_are_serialized_without_blocking_the_consumer_lock()
    {
        DocumentChangeBroker broker = new();
        List<string> observed = [];
        TaskCompletionSource firstEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await broker.NotifyOpenedAsync(Snapshot(1), CancellationToken.None);
        broker.Attach(
            async (document, _) =>
            {
                observed.Add($"open:{document.Version}");
                firstEntered.TrySetResult();
                await releaseFirst.Task;
            },
            (document, _) =>
            {
                observed.Add($"change:{document.Version}");
                return Task.CompletedTask;
            },
            (document, _) =>
            {
                observed.Add($"close:{document.Version}");
                return Task.CompletedTask;
            });

        try
        {
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            TaskCompletionSource changeEnqueued = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task changeDelivery = Task.Run(async () =>
            {
                Task delivery = broker.NotifyChangedAsync(Snapshot(2), CancellationToken.None);
                changeEnqueued.TrySetResult();
                await delivery;
            });
            await changeEnqueued.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(changeDelivery.IsCompleted);

            releaseFirst.TrySetResult();
            await Task.WhenAll(changeDelivery, broker.WaitForIdleAsync())
                .WaitAsync(TimeSpan.FromSeconds(5));
            await broker.NotifyClosedAsync(Snapshot(2), CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));
            await broker.NotifyOpenedAsync(Snapshot(2, text: "reopened"), CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(["open:1", "change:2", "close:2", "open:2"], observed);
        }
        finally
        {
            releaseFirst.TrySetResult();
        }
    }

    [Fact]
    public async Task Many_large_full_sync_changes_keep_one_snapshot_and_overflow_is_explicit()
    {
        DocumentChangeBroker broker = new();
        string largeText = new('x', 64 * 1024);
        await broker.NotifyOpenedAsync(Snapshot(1, text: largeText), CancellationToken.None);

        for (int version = 2; version <= 1000; version++)
            await broker.NotifyChangedAsync(Snapshot(version, text: largeText), CancellationToken.None);

        Assert.Equal(1, broker.BufferedNotificationCount);
        Assert.Equal(1, broker.BufferedUriCount);
        Assert.Equal(largeText.Length, broker.BufferedTextCodeUnits);

        int observedVersion = 0;
        broker.Attach(
            (document, _) =>
            {
                observedVersion = document.Version;
                return Task.CompletedTask;
            },
            (_, _) => Task.CompletedTask,
            (_, _) => Task.CompletedTask);
        await broker.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1000, observedVersion);

        DocumentChangeBroker distinctUris = new();
        for (int index = 0; index < DocumentChangeBroker.MaximumPendingUris; index++)
        {
            string uri = $"file:///broker/{index}.flet";
            await distinctUris.NotifyOpenedAsync(Snapshot(1, uri, "x"), CancellationToken.None);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await distinctUris.NotifyOpenedAsync(
                Snapshot(1, "file:///broker/overflow.flet", "x"), CancellationToken.None));
        Assert.Equal(DocumentChangeBroker.MaximumPendingUris, distinctUris.BufferedUriCount);

        DocumentChangeBroker eventLimit = new();
        for (int index = 0; index < DocumentChangeBroker.MaximumPendingEvents; index++)
            await eventLimit.NotifyClosedAsync(Snapshot(index, text: "x"), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await eventLimit.NotifyClosedAsync(Snapshot(300, text: "x"), CancellationToken.None));
        Assert.Equal(DocumentChangeBroker.MaximumPendingEvents, eventLimit.BufferedNotificationCount);

        DocumentChangeBroker oversized = new();
        string tooLarge = new('x', DocumentChangeBroker.MaximumPendingTextCodeUnits + 1);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await oversized.NotifyOpenedAsync(Snapshot(1, text: tooLarge), CancellationToken.None));
        Assert.Equal(0, oversized.BufferedNotificationCount);
    }
}
