using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>The protocol layer: lifecycle, version negotiation, errors, schemas, cancellation and progress.</summary>
public sealed class ProtocolTests
{
    private static readonly string[] ExpectedTools =
    [
        "frog_check", "frog_explain", "frog_fix", "frog_definition", "frog_references", "frog_hover", "frog_test",
        "frog_verify_snippet",
    ];

    private static McpServer FrogletServer() => FrogletMcpServer.Create(new FrogletMcpOptions());

    [Theory]
    [InlineData("2025-11-25", "2025-11-25")]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2024-11-05", "2024-11-05")]
    [InlineData("2099-01-01", "2025-11-25")]
    public async Task InitializeNegotiatesTheProtocolVersion(string requested, string expected)
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        JsonObject result = await client.InitializeAsync(requested);

        Assert.Equal(expected, result["protocolVersion"]!.GetValue<string>());
        Assert.Equal("froglet", result["serverInfo"]!["name"]!.GetValue<string>());
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Contains("frog_check", result["instructions"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsAreListedWithSchemasAndAnnotations()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        await client.InitializeAsync();
        JsonObject response = await client.RequestAsync("tools/list");
        JsonArray tools = (JsonArray)response["result"]!["tools"]!;

        Assert.Equal(ExpectedTools, tools.Select(tool => tool!["name"]!.GetValue<string>()).ToArray());
        foreach (JsonNode? tool in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool!["description"]!.GetValue<string>()));
            Assert.Equal("object", tool["inputSchema"]!["type"]!.GetValue<string>());
            Assert.False(tool["inputSchema"]!["additionalProperties"]!.GetValue<bool>());
            Assert.Equal("object", tool["outputSchema"]!["type"]!.GetValue<string>());
            Assert.NotNull(tool["annotations"]!["readOnlyHint"]);
        }
        Assert.False(tools.Single(tool => tool!["name"]!.GetValue<string>() == "frog_fix")!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.True(tools.Single(tool => tool!["name"]!.GetValue<string>() == "frog_check")!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
    }

    [Fact]
    public async Task PingIsAnsweredEvenBeforeInitialize()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        JsonObject response = await client.RequestAsync("ping");
        Assert.NotNull(response["result"]);
    }

    [Fact]
    public async Task RequestsBeforeInitializeAreRefused()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        JsonObject response = await client.RequestAsync("tools/list");
        Assert.Equal(McpServer.InvalidRequest, response["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ProtocolErrorsUseTheJsonRpcCodes()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        await client.InitializeAsync();

        JsonObject unknownMethod = await client.RequestAsync("resources/list");
        Assert.Equal(McpServer.MethodNotFound, unknownMethod["error"]!["code"]!.GetValue<int>());

        JsonObject unknownTool = await client.RequestAsync("tools/call", new JsonObject { ["name"] = "frog_build" });
        Assert.Equal(McpServer.InvalidParams, unknownTool["error"]!["code"]!.GetValue<int>());
        Assert.Contains("frog_check", unknownTool["error"]!["message"]!.GetValue<string>());

        Task<JsonObject> parseError = client.ExpectAnonymousAsync();
        await client.SendRawAsync("{ this is not json");
        Assert.Equal(McpServer.ParseError, (await parseError)["error"]!["code"]!.GetValue<int>());

        Task<JsonObject> batch = client.ExpectAnonymousAsync();
        await client.SendRawAsync("""[{"jsonrpc":"2.0","id":90,"method":"ping"}]""");
        Assert.Equal(McpServer.InvalidRequest, (await batch)["error"]!["code"]!.GetValue<int>());

        JsonObject stringId = await client.RequestAsync("ping", id: JsonValue.Create("v1"));
        Assert.Equal("v1", stringId["id"]!.GetValue<string>());
        TaskCompletionSource<JsonObject> oldRpc = client.Expect(JsonValue.Create(91));
        await client.SendRawAsync("""{"jsonrpc":"1.0","id":91,"method":"ping"}""");
        Assert.Equal(McpServer.InvalidRequest, (await oldRpc.Task.WaitAsync(McpTestClient.DefaultTimeout))["error"]!["code"]!.GetValue<int>());

        // Still serving after every one of those.
        Assert.NotNull((await client.RequestAsync("ping"))["result"]);
        Assert.Empty(client.UnparsedLines);
    }

    [Fact]
    public async Task InvalidArgumentsAreToolErrorsTheModelCanRead()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        await client.InitializeAsync();

        JsonObject unknown = await client.CallToolAsync("frog_check", new JsonObject { ["file_path"] = "x.flet" });
        Assert.True(unknown["isError"]!.GetValue<bool>());
        Assert.Contains("Unknown argument 'file_path'", unknown["content"]![0]!["text"]!.GetValue<string>());
        Assert.Contains("path", unknown["content"]![0]!["text"]!.GetValue<string>());

        JsonObject missing = await client.CallToolAsync("frog_explain", new JsonObject());
        Assert.True(missing["isError"]!.GetValue<bool>());
        Assert.Contains("'code' is required", missing["content"]![0]!["text"]!.GetValue<string>());

        JsonObject wrongType = await client.CallToolAsync("frog_hover", new JsonObject
        {
            ["file"] = "a.flet", ["line"] = "three", ["column"] = 1,
        });
        Assert.True(wrongType["isError"]!.GetValue<bool>());
        Assert.Contains("'line' must be an integer", wrongType["content"]![0]!["text"]!.GetValue<string>());

        JsonObject belowMinimum = await client.CallToolAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "print(1)", ["maxInstructions"] = 0,
        });
        Assert.True(belowMinimum["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ToolResultsCarryStructuredContentAndItsTextCopy()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletServer());
        await client.InitializeAsync();
        JsonObject result = await client.CallToolAsync("frog_explain", new JsonObject { ["code"] = "FLET1202" });

        Assert.False(result["isError"]!.GetValue<bool>());
        JsonObject structured = (JsonObject)result["structuredContent"]!;
        JsonNode text = JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!;
        Assert.True(JsonNode.DeepEquals(structured, text));
        Assert.Equal("text", result["content"]![0]!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task ACancelledCallStopsAndGetsNoResponse()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> observedCancellation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        McpToolDefinition slow = new("slow", "Slow", "Waits until cancelled.", McpSchema.Object(new JsonObject()), null,
            new McpToolAnnotations(ReadOnly: true), async call =>
            {
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, call.CancellationToken);
                }
                catch (OperationCanceledException)
                {
                    observedCancellation.SetResult(true);
                    throw;
                }
                return new JsonObject();
            });
        await using McpTestClient client = McpTestClient.InProcess(
            new McpServer(new McpServerIdentity("test", "Test", "1", null), [slow]));
        await client.InitializeAsync();

        TaskCompletionSource<JsonObject> response = client.Expect(JsonValue.Create("slow-1"));
        await client.SendRawAsync("""{"jsonrpc":"2.0","id":"slow-1","method":"tools/call","params":{"name":"slow"}}""");
        await started.Task.WaitAsync(McpTestClient.DefaultTimeout);
        await client.NotifyAsync("notifications/cancelled", new JsonObject { ["requestId"] = "slow-1", ["reason"] = "test" });

        Assert.True(await observedCancellation.Task.WaitAsync(McpTestClient.DefaultTimeout));
        // A later request is answered; the cancelled one never is.
        Assert.NotNull((await client.RequestAsync("ping"))["result"]);
        await Task.Delay(200);
        Assert.False(response.Task.IsCompleted);
    }

    [Fact]
    public async Task ProgressIsReportedForACallThatAsksForIt()
    {
        McpToolDefinition counting = new("count", "Count", "Reports progress.", McpSchema.Object(new JsonObject()), null,
            new McpToolAnnotations(ReadOnly: true), async call =>
            {
                for (int step = 1; step <= 3; step++)
                    await call.ReportProgressAsync(step, 3, $"step {step}");
                return new JsonObject { ["done"] = true };
            });
        await using McpTestClient client = McpTestClient.InProcess(
            new McpServer(new McpServerIdentity("test", "Test", "1", null), [counting]));
        await client.InitializeAsync();

        JsonObject response = await client.RequestAsync("tools/call", new JsonObject
        {
            ["name"] = "count",
            ["_meta"] = new JsonObject { ["progressToken"] = "token-7" },
        });
        Assert.True(response["result"]!["structuredContent"]!["done"]!.GetValue<bool>());

        JsonObject last = await client.WaitForNotificationAsync(message =>
            message["method"]!.GetValue<string>() == "notifications/progress" &&
            message["params"]!["progress"]!.GetValue<double>() == 3);
        Assert.Equal("token-7", last["params"]!["progressToken"]!.GetValue<string>());
        Assert.Equal(3, last["params"]!["total"]!.GetValue<double>());
        Assert.Equal(3, client.Notifications.Count(message => message["method"]!.GetValue<string>() == "notifications/progress"));
    }

    [Fact]
    public async Task ACallWithoutProgressTokenSendsNoProgress()
    {
        McpToolDefinition counting = new("count", "Count", "Reports progress.", McpSchema.Object(new JsonObject()), null,
            new McpToolAnnotations(ReadOnly: true), async call =>
            {
                await call.ReportProgressAsync(1, 1);
                return new JsonObject();
            });
        await using McpTestClient client = McpTestClient.InProcess(
            new McpServer(new McpServerIdentity("test", "Test", "1", null), [counting]));
        await client.InitializeAsync();
        await client.CallToolAsync("count");
        Assert.DoesNotContain(client.Notifications, message => message["method"]!.GetValue<string>() == "notifications/progress");
    }

    [Fact]
    public async Task AToolThatThrowsReportsAnErrorAndTheServerKeepsServing()
    {
        McpToolDefinition broken = new("broken", "Broken", "Throws.", McpSchema.Object(new JsonObject()), null,
            new McpToolAnnotations(ReadOnly: true), _ => throw new InvalidOperationException("boom"));
        await using McpTestClient client = McpTestClient.InProcess(
            new McpServer(new McpServerIdentity("test", "Test", "1", null), [broken]));
        await client.InitializeAsync();

        JsonObject result = await client.CallToolAsync("broken");
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Contains("boom", result["content"]![0]!["text"]!.GetValue<string>());
        Assert.NotNull((await client.RequestAsync("ping"))["result"]);
    }
}
