using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// A call that finishes while the server stops, or while the client cancels it. Regression: the call disposed its
/// cancellation source in its <c>finally</c>, which could run between the moment <c>RunAsync</c> (shutting down) or a
/// <c>notifications/cancelled</c> looked the source up and the moment it called <c>Cancel()</c> — that threw
/// <see cref="ObjectDisposedException"/> out of <c>RunAsync</c> (seen as an occasional failure of
/// <c>NavigationAndRunToolTests.ASnippetsOutputIsCapped</c>), and a late cancellation could stop the server.
/// </summary>
public sealed class McpServerShutdownTests
{
    private const int Timeout = 120_000;
    private const int Rounds = 400;

    private static McpServer Server() =>
        new(new McpServerIdentity("test", "Test", "1", null),
        [
            new McpToolDefinition("instant", "Instant", "Returns at once.", McpSchema.Object(new JsonObject()), null,
                new McpToolAnnotations(ReadOnly: true), _ => Task.FromResult(new JsonObject { ["done"] = true }))
        ]);

    [Fact(Timeout = Timeout)]
    public async Task AServerStoppingWhileACallFinishesStopsCleanly()
    {
        for (int round = 0; round < Rounds; round++)
        {
            McpTestClient client = McpTestClient.InProcess(Server());
            await client.InitializeAsync();
            JsonObject result = await client.CallToolAsync("instant");
            Assert.True(result["structuredContent"]!["done"]!.GetValue<bool>());
            // Closing the input right after the answer stops the server while the call is still in its finally.
            await client.DisposeAsync();
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task ACancellationArrivingAsTheCallFinishesIsHarmless()
    {
        McpTestClient client = McpTestClient.InProcess(Server());
        await client.InitializeAsync();
        for (int round = 0; round < Rounds; round++)
        {
            string id = "call-" + round;
            TaskCompletionSource<JsonObject> response = client.Expect(JsonValue.Create(id));
            await client.SendRawAsync("{\"jsonrpc\":\"2.0\",\"id\":\"" + id +
                "\",\"method\":\"tools/call\",\"params\":{\"name\":\"instant\"}}");
            await client.NotifyAsync("notifications/cancelled", new JsonObject { ["requestId"] = id, ["reason"] = "race" });
            // Answered or cancelled, either is fine; what matters is that the server is still there.
            await Task.WhenAny(response.Task, Task.Delay(5));
        }
        Assert.NotNull((await client.RequestAsync("ping"))["result"]);
        await client.DisposeAsync();
    }
}
