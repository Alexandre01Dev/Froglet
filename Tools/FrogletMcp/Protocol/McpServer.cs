using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.LanguageServer.Mcp.Protocol;

/// <summary>Who the server says it is in <c>initialize</c>.</summary>
public sealed record McpServerIdentity(string Name, string Title, string Version, string? Instructions);

/// <summary>
/// A Model Context Protocol server over a pair of streams: JSON-RPC 2.0, one message per line (the stdio
/// transport). It offers tools only.
/// </summary>
/// <remarks>
/// <para>
/// Written against the specification rather than an SDK so <c>frog</c>, a single self-contained file, takes
/// no dependency for it. What it implements: the <c>initialize</c> handshake with version negotiation,
/// <c>ping</c>, <c>tools/list</c>, <c>tools/call</c> (arguments checked against the tool's schema,
/// <c>structuredContent</c> with its text copy), <c>notifications/cancelled</c> (the call stops and no
/// response is sent), and <c>notifications/progress</c> for calls that carry a <c>progressToken</c>.
/// </para>
/// <para>
/// Standard output carries the protocol and nothing else: tools never print there, and the server's own
/// log goes to standard error, which the transport reserves for that.
/// </para>
/// </remarks>
public sealed class McpServer
{
    /// <summary>The protocol versions this server speaks, newest first.</summary>
    public static readonly IReadOnlyList<string> SupportedProtocolVersions =
        ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;

    private static readonly JsonSerializerOptions WireOptions = new()
    {
        // Non-ASCII stays readable; control characters (newlines included) are still escaped, so a
        // message never spans two lines.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private readonly McpServerIdentity _identity;
    private readonly Dictionary<string, McpToolDefinition> _tools;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _inFlight = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Task, byte> _running = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private Stream? _output;
    private volatile bool _initialized;

    public McpServer(McpServerIdentity identity, IEnumerable<McpToolDefinition> tools)
    {
        _identity = identity;
        _tools = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
    }

    /// <summary>The protocol version agreed with the client; null before <c>initialize</c>.</summary>
    public string? NegotiatedProtocolVersion { get; private set; }

    /// <summary>The client's <c>clientInfo.name</c>, for the log.</summary>
    public string? ClientName { get; private set; }

    public IReadOnlyCollection<McpToolDefinition> Tools => _tools.Values;

    /// <summary>
    /// Serves until <paramref name="input"/> ends (the client closed it: the stdio way to stop) or
    /// <paramref name="cancellationToken"/> fires. Calls still running are then cancelled.
    /// </summary>
    public async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        _output = output;
        using StreamReader reader = new(input, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            detectEncodingFromByteOrderMarks: false, bufferSize: 1 << 16, leaveOpen: true);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                await ReceiveAsync(line);
            }
        }
        finally
        {
            foreach (CancellationTokenSource pending in _inFlight.Values)
                CancelUnlessFinished(pending);
            await Task.WhenAll(_running.Keys);
        }
    }

    /// <summary>
    /// Cancels a call's source, which the call itself disposes in its <c>finally</c> once it has answered: between
    /// looking the source up and cancelling it, the call may have finished. That is a call that needs no cancelling,
    /// not an error — it used to throw <see cref="ObjectDisposedException"/> out of the server.
    /// </summary>
    private static void CancelUnlessFinished(CancellationTokenSource pending)
    {
        try
        {
            pending.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The call completed and disposed its source in the meantime.
        }
    }

    private async Task ReceiveAsync(string line)
    {
        JsonNode? message;
        try
        {
            message = JsonNode.Parse(line);
        }
        catch (JsonException exception)
        {
            await SendErrorAsync(null, ParseError, "Parse error: " + exception.Message);
            return;
        }

        if (message is JsonArray)
        {
            // JSON-RPC batches left MCP in 2025-06-18; answering each element would be guessing.
            await SendErrorAsync(null, InvalidRequest, "Batches are not supported: send one JSON-RPC message per line.");
            return;
        }
        if (message is not JsonObject request)
        {
            await SendErrorAsync(null, InvalidRequest, "A JSON-RPC message must be an object.");
            return;
        }

        JsonNode? id = request["id"];
        bool hasId = request.ContainsKey("id");
        string? method = request["method"] is JsonValue methodValue && methodValue.TryGetValue(out string? name) ? name : null;

        if (method is null)
        {
            // A response to a request of ours: this server sends none, so there is nothing to match.
            if (request.ContainsKey("result") || request.ContainsKey("error"))
                return;
            await SendErrorAsync(hasId ? id : null, InvalidRequest, "The message has no 'method'.");
            return;
        }

        if (request["jsonrpc"]?.GetValueKind() != JsonValueKind.String || request["jsonrpc"]!.GetValue<string>() != "2.0")
        {
            if (hasId)
                await SendErrorAsync(id, InvalidRequest, "Only JSON-RPC 2.0 is spoken here ('jsonrpc': '2.0').");
            return;
        }

        JsonObject parameters = request["params"] as JsonObject ?? new JsonObject();

        if (!hasId)
        {
            HandleNotification(method, parameters);
            return;
        }

        if (id is null || id.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number))
        {
            await SendErrorAsync(null, InvalidRequest, "A request id must be a string or a number.");
            return;
        }

        await HandleRequestAsync(id, method, parameters);
    }

    private void HandleNotification(string method, JsonObject parameters)
    {
        switch (method)
        {
            case "notifications/initialized":
                ServerLog.Debug("mcp: client reports initialized");
                break;
            case "notifications/cancelled":
                if (parameters["requestId"] is { } requestId &&
                    _inFlight.TryGetValue(Key(requestId), out CancellationTokenSource? pending))
                {
                    string reason = parameters["reason"]?.GetValueKind() == JsonValueKind.String
                        ? parameters["reason"]!.GetValue<string>()
                        : "no reason given";
                    ServerLog.Information($"mcp: request {requestId.ToJsonString()} cancelled by the client ({reason})");
                    CancelUnlessFinished(pending);
                }
                break;
            default:
                // Unknown notifications are ignored, as JSON-RPC requires.
                ServerLog.Debug($"mcp: ignored notification '{method}'");
                break;
        }
    }

    private async Task HandleRequestAsync(JsonNode id, string method, JsonObject parameters)
    {
        if (method == "initialize")
        {
            await SendResultAsync(id, Initialize(parameters));
            return;
        }
        if (method == "ping")
        {
            await SendResultAsync(id, new JsonObject());
            return;
        }
        if (!_initialized)
        {
            await SendErrorAsync(id, InvalidRequest, "The server is not initialized yet: send 'initialize' first.");
            return;
        }

        switch (method)
        {
            case "tools/list":
                await SendResultAsync(id, new JsonObject
                {
                    ["tools"] = new JsonArray(_tools.Values.Select(tool => (JsonNode)tool.Describe()).ToArray()),
                });
                return;
            case "tools/call":
                StartToolCall(id, parameters);
                return;
            default:
                await SendErrorAsync(id, MethodNotFound, $"Method not found: '{method}'.");
                return;
        }
    }

    private JsonObject Initialize(JsonObject parameters)
    {
        string? requested = parameters["protocolVersion"]?.GetValueKind() == JsonValueKind.String
            ? parameters["protocolVersion"]!.GetValue<string>()
            : null;
        // Echo the client's version when it is one of ours; otherwise propose our newest and let the
        // client decide whether it can speak it.
        NegotiatedProtocolVersion = requested is not null && SupportedProtocolVersions.Contains(requested)
            ? requested
            : SupportedProtocolVersions[0];
        ClientName = parameters["clientInfo"]?["name"]?.GetValueKind() == JsonValueKind.String
            ? parameters["clientInfo"]!["name"]!.GetValue<string>()
            : null;
        _initialized = true;
        ServerLog.Information(
            $"mcp: initialize from '{ClientName ?? "<unknown client>"}', protocol {requested ?? "<none>"} → {NegotiatedProtocolVersion}");

        JsonObject result = new()
        {
            ["protocolVersion"] = NegotiatedProtocolVersion,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false },
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = _identity.Name,
                ["title"] = _identity.Title,
                ["version"] = _identity.Version,
            },
        };
        if (_identity.Instructions is not null)
            result["instructions"] = _identity.Instructions;
        return result;
    }

    private void StartToolCall(JsonNode id, JsonObject parameters)
    {
        string key = Key(id);
        CancellationTokenSource cancellation = new();
        if (!_inFlight.TryAdd(key, cancellation))
        {
            cancellation.Dispose();
            _ = SendErrorAsync(id, InvalidRequest, $"The request id {id.ToJsonString()} is already in use.");
            return;
        }

        Task call = Task.Run(async () =>
        {
            try
            {
                JsonObject? result = await CallToolAsync(id, parameters, cancellation.Token);
                if (result is not null)
                    await SendResultAsync(id, result);
            }
            catch (Exception exception) when (!cancellation.IsCancellationRequested)
            {
                // A defect of the server itself, outside any tool: the request still gets its answer, so
                // the client never waits for a response that will not come.
                ServerLog.Error($"mcp: tools/call {id.ToJsonString()} failed: {exception}");
                await SendErrorAsync(id, InternalError, $"Internal error: {exception.GetType().Name}: {exception.Message}");
            }
            finally
            {
                _inFlight.TryRemove(key, out _);
                cancellation.Dispose();
            }
        });
        _running.TryAdd(call, 0);
        _ = call.ContinueWith(done => _running.TryRemove(done, out _), TaskScheduler.Default);
    }

    /// <summary>The <c>CallToolResult</c>; null when the call was cancelled, which gets no response.</summary>
    private async Task<JsonObject?> CallToolAsync(JsonNode id, JsonObject parameters, CancellationToken cancellationToken)
    {
        string? name = parameters["name"]?.GetValueKind() == JsonValueKind.String ? parameters["name"]!.GetValue<string>() : null;
        if (name is null || !_tools.TryGetValue(name, out McpToolDefinition? tool))
        {
            string known = string.Join(", ", _tools.Keys.Order(StringComparer.Ordinal));
            await SendErrorAsync(id, InvalidParams,
                name is null ? "tools/call needs a 'name'." : $"Unknown tool '{name}'. Tools: {known}.");
            return null;
        }

        JsonObject arguments;
        switch (parameters["arguments"])
        {
            case null:
                arguments = new JsonObject();
                break;
            case JsonObject given:
                arguments = (JsonObject)given.DeepClone();
                break;
            default:
                return ToolError("The 'arguments' of a tool call must be an object.");
        }

        string? invalid = McpSchema.Validate(tool.InputSchema, arguments);
        if (invalid is not null)
            return ToolError($"{tool.Name}: {invalid}");

        JsonNode? progressToken = parameters["_meta"]?["progressToken"];
        McpToolCall call = new(tool.Name, arguments, cancellationToken, (progress, total, message) =>
            progressToken is null ? Task.CompletedTask : SendProgressAsync(progressToken, progress, total, message));

        try
        {
            JsonObject structured = await tool.Handler(call);
            cancellationToken.ThrowIfCancellationRequested();
            return new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = structured.ToJsonString(WireOptions),
                }),
                ["structuredContent"] = structured,
                ["isError"] = false,
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // MCP: a cancelled request gets no response at all.
            return null;
        }
        catch (McpToolException exception)
        {
            return ToolError(exception.Message);
        }
        catch (Exception exception)
        {
            ServerLog.Error($"mcp: {tool.Name} failed: {exception}");
            return ToolError($"{tool.Name} failed inside the server: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private static JsonObject ToolError(string message) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = message }),
        ["isError"] = true,
    };

    private Task SendProgressAsync(JsonNode token, double progress, double? total, string? message)
    {
        JsonObject parameters = new() { ["progressToken"] = token.DeepClone(), ["progress"] = progress };
        if (total is not null)
            parameters["total"] = total.Value;
        if (message is not null)
            parameters["message"] = message;
        return SendAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "notifications/progress",
            ["params"] = parameters,
        });
    }

    private Task SendResultAsync(JsonNode id, JsonObject result) => SendAsync(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id.DeepClone(),
        ["result"] = result,
    });

    private Task SendErrorAsync(JsonNode? id, int code, string message) => SendAsync(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    });

    private async Task SendAsync(JsonObject message)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(message.ToJsonString(WireOptions) + "\n");
        await _writeGate.WaitAsync();
        try
        {
            await _output!.WriteAsync(bytes);
            await _output.FlushAsync();
        }
        catch (IOException exception)
        {
            // The client went away; the read loop will see the end of its input.
            ServerLog.Debug($"mcp: could not write a message: {exception.Message}");
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static string Key(JsonNode id) => id.ToJsonString();
}
