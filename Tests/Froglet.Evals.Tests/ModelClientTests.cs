using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Froglet.Evals.Models;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class OpenAiCompatibleClientTests
{
    private const string Answer = """
        {"choices":[{"message":{"role":"assistant","content":"```froglet\nprint(1)\n```"}}],
         "usage":{"prompt_tokens":120,"completion_tokens":30}}
        """;

    private static ModelRequest Request() => new(
        "You write Froglet.",
        [new ModelMessage("user", "Print 1."), new ModelMessage("assistant", "print(2)"), new ModelMessage("user", "Wrong.")],
        new EvalCall("basics-print", "bare-check", 1, 2));

    /// <summary>Answers each request with the next of <paramref name="replies"/> and keeps what it was sent.</summary>
    private sealed class FakeServer(params (HttpStatusCode Status, string Body)[] replies) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Received.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            (HttpStatusCode status, string body) = replies[Math.Min(Received.Count - 1, replies.Length - 1)];
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static OpenAiCompatibleClient Client(FakeServer server, double? temperature = null, string? keyVariable = null) =>
        new(new ModelProfile("local", "openai", BaseUrl: "http://localhost:8080/v1/", Model: "small-coder",
            Temperature: temperature, MaxOutputTokens: 512, ApiKeyEnv: keyVariable), server)
        {
            RetryDelays = [TimeSpan.Zero, TimeSpan.Zero],
        };

    [Fact]
    public async Task SendsTheConversationAndReadsTheUsage()
    {
        FakeServer server = new((HttpStatusCode.OK, Answer));

        ModelReply reply = await Client(server).CompleteAsync(Request(), CancellationToken.None);

        Assert.Equal("```froglet\nprint(1)\n```", reply.Text);
        Assert.Equal(120, reply.InputTokens);
        Assert.Equal(30, reply.OutputTokens);

        (HttpRequestMessage request, string body) = Assert.Single(server.Received);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://localhost:8080/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Null(request.Headers.Authorization);
        JsonNode json = JsonNode.Parse(body)!;
        Assert.Equal("small-coder", json["model"]!.GetValue<string>());
        Assert.Equal(512, json["max_tokens"]!.GetValue<int>());
        Assert.Null(json["temperature"]);
        JsonArray messages = json["messages"]!.AsArray();
        Assert.Equal(new[] { "system", "user", "assistant", "user" }, messages.Select(message => message!["role"]!.GetValue<string>()));
        Assert.Equal("You write Froglet.", messages[0]!["content"]!.GetValue<string>());
        Assert.Equal("Wrong.", messages[3]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task SendsTheTemperatureAndTheKeyWhenTheProfileHasThem()
    {
        string variable = "FROG_EVALS_TEST_KEY_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, "secret-for-test");
        try
        {
            FakeServer server = new((HttpStatusCode.OK, Answer));

            await Client(server, temperature: 0.2, keyVariable: variable).CompleteAsync(Request(), CancellationToken.None);

            (HttpRequestMessage request, string body) = Assert.Single(server.Received);
            Assert.Equal(0.2, JsonNode.Parse(body)!["temperature"]!.GetValue<double>());
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("secret-for-test", request.Headers.Authorization.Parameter);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public async Task RetriesAServerError()
    {
        FakeServer server = new((HttpStatusCode.InternalServerError, "busy"), (HttpStatusCode.OK, Answer));

        ModelReply reply = await Client(server).CompleteAsync(Request(), CancellationToken.None);

        Assert.Equal(2, server.Received.Count);
        Assert.Equal(server.Received[0].Body, server.Received[1].Body);
        Assert.Equal(30, reply.OutputTokens);
    }

    [Fact]
    public async Task GivesUpAfterTheLastRetry()
    {
        FakeServer server = new((HttpStatusCode.ServiceUnavailable, "down"));

        ModelException error = await Assert.ThrowsAsync<ModelException>(() => Client(server).CompleteAsync(Request(), CancellationToken.None));

        Assert.Equal(3, server.Received.Count);
        Assert.Contains("answered 503: down", error.Message);
    }

    [Fact]
    public async Task ARefusedRequestIsNotRetried()
    {
        FakeServer server = new((HttpStatusCode.BadRequest, "{\"error\":\"bad model\"}"));

        ModelException error = await Assert.ThrowsAsync<ModelException>(() => Client(server).CompleteAsync(Request(), CancellationToken.None));

        Assert.Single(server.Received);
        Assert.Contains("answered 400", error.Message);
    }

    [Theory]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}", "ok")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"ok\"}}],\"usage\":null}", "ok")]
    public void UsageIsOptional(string json, string text)
    {
        ModelReply reply = OpenAiCompatibleClient.Parse(json);

        Assert.Equal(text, reply.Text);
        Assert.Null(reply.InputTokens);
        Assert.Null(reply.OutputTokens);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"choices\":[]}")]
    public void AnUnreadableReplyIsAModelException(string json)
    {
        Assert.Throws<ModelException>(() => OpenAiCompatibleClient.Parse(json));
    }

    [Fact]
    public void AProfileWithoutUrlOrModelIsRefused()
    {
        Assert.Throws<EvalException>(() => new OpenAiCompatibleClient(new ModelProfile("x", "openai", Model: "m")));
        Assert.Throws<EvalException>(() => new OpenAiCompatibleClient(new ModelProfile("x", "openai", BaseUrl: "http://localhost:1/v1")));
    }
}

public sealed class CommandClientTests
{
    private static ModelRequest Request() => new(
        "You write \"Froglet\".",
        [new ModelMessage("user", "Print 1."), new ModelMessage("assistant", "print(2)"), new ModelMessage("user", "Wrong.")],
        new EvalCall("basics-print", "bare-check", 1, 2));

    /// <summary>A program that prints what it reads: <c>sort</c> on Windows (one line stays one line), <c>cat</c> elsewhere.</summary>
    private static string[] Echo => OperatingSystem.IsWindows() ? ["sort.exe"] : ["cat"];

    [Fact]
    public void FollowsADottedPath()
    {
        JsonNode root = JsonNode.Parse("""{"content":[{"type":"text","text":"hi"}],"usage":{"input_tokens":7}}""")!;

        Assert.Equal("hi", CommandClient.At(root, "content.0.text")!.GetValue<string>());
        Assert.Equal(7, CommandClient.At(root, "usage.input_tokens")!.GetValue<int>());
        Assert.Null(CommandClient.At(root, "content.1.text"));
        Assert.Null(CommandClient.At(root, "usage.input_tokens.more"));
        Assert.Null(CommandClient.At(root, "missing"));
    }

    [Fact]
    public void ReadsTheReplyAndTheTokens()
    {
        ModelProfile profile = new("cli", "command", Command: ["x"], Reply: "content.0.text",
            InputTokens: "usage.input_tokens", OutputTokens: "usage.output_tokens");

        ModelReply reply = CommandClient.Read("""{"content":[{"text":"done"}],"usage":{"input_tokens":11,"output_tokens":4}}""", profile);

        Assert.Equal(new ModelReply("done", 11, 4), reply);
        Assert.Equal(new ModelReply("plain text\n", null, null), CommandClient.Read("plain text\n", profile with { Reply = null }));
        Assert.Throws<ModelException>(() => CommandClient.Read("""{"content":[]}""", profile));
        Assert.Throws<ModelException>(() => CommandClient.Read("oops", profile));
    }

    [Fact]
    public void AddsUpTokenCountersAndRefusesAReportedError()
    {
        ModelProfile profile = new("cli", "command", Command: ["x"], Reply: "result",
            InputTokens: "usage.input_tokens+usage.cache_creation_input_tokens+usage.cache_read_input_tokens",
            OutputTokens: "usage.output_tokens", ErrorFlag: "is_error");

        ModelReply reply = CommandClient.Read(
            """{"is_error":false,"result":"ok","usage":{"input_tokens":2,"cache_creation_input_tokens":572,"cache_read_input_tokens":0,"output_tokens":4}}""",
            profile);

        Assert.Equal(new ModelReply("ok", 574, 4), reply);
        ModelException limit = Assert.Throws<ModelException>(
            () => CommandClient.Read("""{"is_error":true,"result":"Usage limit reached"}""", profile));
        Assert.Contains("Usage limit reached", limit.Message);
        Assert.Null(CommandClient.Sum(JsonNode.Parse("{}"), "usage.input_tokens+usage.other"));
    }

    [Fact]
    public async Task RunsAProgramAndReadsWhatItPrints()
    {
        using TempFolder folder = new();
        ModelProfile profile = new("echo", "command", Command: Echo,
            Stdin: """{"content":[{"text":{system_json}}],"messages":{messages_json},"model":"{model}"}""",
            Reply: "content.0.text", Model: "tiny") { Directory = folder.Path };

        ModelReply reply = await new CommandClient(profile).CompleteAsync(Request(), CancellationToken.None);

        Assert.Equal("You write \"Froglet\".", reply.Text);
        Assert.Null(reply.InputTokens);
    }

    [Fact]
    public async Task ALeadingAtIsEscapedWhenTheProfileAsks()
    {
        using TempFolder folder = new();
        ModelProfile profile = new("echo", "command", Command: Echo,
            Stdin: """{"content":[{"text":{system_json}}],"messages":{messages_json}}""",
            Reply: "messages.0.content", LeadingAtEscape: "\\@") { Directory = folder.Path };
        ModelRequest request = new("@system.txt", [new ModelMessage("user", "@secrets.txt and more")], new EvalCall("t", "bare", 1, 1));

        ModelReply escaped = await new CommandClient(profile).CompleteAsync(request, CancellationToken.None);
        ModelReply asWritten = await new CommandClient(profile with { LeadingAtEscape = null }).CompleteAsync(request, CancellationToken.None);

        Assert.Equal("\\@secrets.txt and more", escaped.Text);
        Assert.Equal("@secrets.txt and more", asWritten.Text);
    }

    [Fact]
    public async Task TheConversationIsPlainTextInPrompt()
    {
        using TempFolder folder = new();
        ModelProfile profile = new("echo", "command", Command: Echo, Stdin: "{prompt}") { Directory = folder.Path };

        ModelReply reply = await new CommandClient(profile).CompleteAsync(Request(), CancellationToken.None);

        string text = reply.Text.Replace("\r\n", "\n");
        // sort reorders lines, so only the pieces are checked.
        foreach (string piece in new[] { "User:", "Print 1.", "Assistant:", "print(2)", "Wrong." })
            Assert.Contains(piece, text);
    }

    [Fact]
    public async Task AProgramThatFailsIsAModelException()
    {
        using TempFolder folder = new();
        string[] command = OperatingSystem.IsWindows() ? ["cmd.exe", "/d", "/c", "exit", "4"] : ["sh", "-c", "exit 4"];
        ModelProfile profile = new("failing", "command", Command: command) { Directory = folder.Path };

        ModelException error = await Assert.ThrowsAsync<ModelException>(() => new CommandClient(profile).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("exited with code 4", error.Message);
    }

    [Fact]
    public async Task AMissingProgramIsAModelException()
    {
        ModelProfile profile = new("missing", "command", Command: ["frog-evals-no-such-program-" + Guid.NewGuid().ToString("N")]);

        ModelException error = await Assert.ThrowsAsync<ModelException>(() => new CommandClient(profile).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("could not be started", error.Message);
    }

    [Fact]
    public void AProfileWithoutCommandIsRefused()
    {
        Assert.Throws<EvalException>(() => new CommandClient(new ModelProfile("x", "command")));
    }
}

public sealed class ModelProfileTests
{
    [Fact]
    public void FindsAProfileByNameInTheFoldersGiven()
    {
        using TempFolder folder = new();
        folder.Write("models/local.json", """
            // comments are allowed
            { "name": "local", "kind": "openai", "baseUrl": "http://127.0.0.1:11434/v1", "model": "qwen", }
            """);

        ModelProfile profile = ModelProfile.Find("local", [folder.Full("nowhere"), folder.Full("models")]);

        Assert.Equal("qwen", profile.Model);
        Assert.Equal(folder.Full("models"), profile.Directory);
        Assert.IsType<OpenAiCompatibleClient>(ModelClients.Create(profile));
        Assert.Contains("No model profile 'other'", Assert.Throws<EvalException>(() => ModelProfile.Find("other", [folder.Path])).Message);
    }

    [Fact]
    public void TheShippedProfilesLoad()
    {
        string models = Path.Combine(Repository.Root, "Tools", "FrogletEvals", "Models");
        string[] files = Directory.GetFiles(models, "*.json");

        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            ModelProfile profile = ModelProfile.Load(file);
            Assert.Equal(Path.GetFileNameWithoutExtension(file), profile.Name);
            if (profile.Name.Contains("claude", StringComparison.OrdinalIgnoreCase))
                Assert.Null(profile.Temperature);   // current Claude models refuse one
            Assert.NotNull(ModelClients.Create(profile));
        }
    }

    [Fact]
    public void AnUnknownKindIsRefused()
    {
        Assert.Contains("unknown kind 'magic'", Assert.Throws<EvalException>(() => ModelClients.Create(new ModelProfile("x", "magic"))).Message);
    }
}
