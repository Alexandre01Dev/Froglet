using Froglet.LanguageServer.Documents;
using Xunit;

namespace Froglet.LanguageServer.Tests;

public sealed class DocumentChangeBrokerTests
{
    private static TextDocumentState Snapshot(int version) => new(
        "file:///broker/project.flet",
        "/broker/project.flet",
        "froglet",
        version,
        $"// version {version}\n",
        PositionEncoding.Utf16);

    [Fact]
    public async Task Changes_and_close_before_attach_are_replayed_in_order()
    {
        DocumentChangeBroker broker = new();
        List<string> observed = [];

        await broker.NotifyChangedAsync(Snapshot(1), CancellationToken.None);
        await broker.NotifyChangedAsync(Snapshot(2), CancellationToken.None);
        await broker.NotifyClosedAsync(Snapshot(2), CancellationToken.None);

        broker.Attach(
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
        await broker.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["change:1", "change:2", "close:2"], observed);
    }

    [Fact]
    public async Task Changes_during_and_after_attach_are_serialized_without_blocking_the_consumer_lock()
    {
        DocumentChangeBroker broker = new();
        List<string> observed = [];
        TaskCompletionSource firstEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await broker.NotifyChangedAsync(Snapshot(1), CancellationToken.None);
        broker.Attach(
            async (document, _) =>
            {
                observed.Add($"change:{document.Version}");
                if (document.Version == 1)
                {
                    firstEntered.TrySetResult();
                    await releaseFirst.Task;
                }
            },
            (document, _) =>
            {
                observed.Add($"close:{document.Version}");
                return Task.CompletedTask;
            });

        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            TaskCompletionSource secondEnqueued = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task secondDelivery = Task.Run(async () =>
            {
                Task delivery = broker.NotifyChangedAsync(Snapshot(2), CancellationToken.None);
                secondEnqueued.TrySetResult();
                await delivery;
            });
            await secondEnqueued.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Task closeDelivery = broker.NotifyClosedAsync(Snapshot(2), CancellationToken.None);
            Assert.False(secondDelivery.IsCompleted);
            Assert.False(closeDelivery.IsCompleted);

            releaseFirst.TrySetResult();
            await Task.WhenAll(secondDelivery, closeDelivery, broker.WaitForIdleAsync())
                .WaitAsync(TimeSpan.FromSeconds(5));

            Task afterAttach = broker.NotifyChangedAsync(Snapshot(3), CancellationToken.None);
            await afterAttach.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(["change:1", "change:2", "close:2", "change:3"], observed);
        }
        finally
        {
            releaseFirst.TrySetResult();
        }
    }
}
