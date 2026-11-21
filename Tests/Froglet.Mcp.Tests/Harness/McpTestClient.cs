using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp.Protocol;

namespace Froglet.Mcp.Tests.Harness;

/// <summary>
/// A Model Context Protocol client for the tests: JSON-RPC 2.0, one message per line, exactly as an agent
/// speaks to <c>frog mcp</c> over stdio. It talks to a server in this process (through pipes) or to a real
/// child process.
/// </summary>
public sealed class McpTestClient : IAsyncDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly Stream _toServer;
    private readonly StreamReader _fromServer;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> _pending = new(StringComparer.Ordinal);
    private readonly List<JsonObject> _notifications = [];
    private readonly List<string> _unparsed = [];
    private readonly SemaphoreSlim _notified = new(0);
    private readonly Task _reading;
    private readonly Func<ValueTask> _close;
    private readonly Process? _process;
    private readonly StringBuilder _standardError = new();
    private int _nextId;
    private int _disposed;
    private int? _exitCode;

    private McpTestClient(Stream toServer, Stream fromServer, Func<ValueTask> close, Process? process = null)
    {
        _toServer = toServer;
        _fromServer = new StreamReader(fromServer, new UTF8Encoding(false));
        _close = close;
        _process = process;
        _reading = Task.Run(ReadLoop);
    }

    /// <summary>Every notification the server sent so far.</summary>
    public IReadOnlyList<JsonObject> Notifications
    {
        get
        {
            lock (_notifications)
                return _notifications.ToArray();
        }
    }

    /// <summary>Lines that were not JSON: a server must never write any.</summary>
    public IReadOnlyList<string> UnparsedLines
    {
        get
        {
            lock (_unparsed)
                return _unparsed.ToArray();
        }
    }

    public string StandardError
    {
        get
        {
            lock (_standardError)
                return _standardError.ToString();
        }
    }

    /// <summary>A server running in this process, connected through two pipes.</summary>
    public static McpTestClient InProcess(McpServer server)
    {
        Pipe clientToServer = new();
        Pipe serverToClient = new();
        Stream serverInput = clientToServer.Reader.AsStream();
        Stream serverOutput = serverToClient.Writer.AsStream();
        Task running = Task.Run(async () =>
        {
            try
            {
                await server.RunAsync(serverInput, serverOutput);
            }
            finally
            {
                await serverToClient.Writer.CompleteAsync();
            }
        });
        Stream toServer = clientToServer.Writer.AsStream();
        return new McpTestClient(toServer, serverToClient.Reader.AsStream(), async () =>
        {
            await clientToServer.Writer.CompleteAsync();
            await running.WaitAsync(DefaultTimeout);
        });
    }

    /// <summary>A real server process, started with stdio redirected.</summary>
    public static McpTestClient StartProcess(string fileName, IEnumerable<string> arguments, string workingDirectory)
    {
        ProcessStartInfo start = new(fileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        Process process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {fileName}.");

        McpTestClient client = null!;
        client = new McpTestClient(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, async () =>
        {
            process.StandardInput.Close();
            using CancellationTokenSource timeout = new(DefaultTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                client._exitCode = process.ExitCode;
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
            }
        }, process);
        process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is null)
                return;
            lock (client._standardError)
                client._standardError.AppendLine(line.Data);
        };
        process.BeginErrorReadLine();
        return client;
    }

    /// <summary>The process exit code, once <see cref="DisposeAsync"/> waited for it.</summary>
    public int? ExitCode => _exitCode;

    public async Task SendRawAsync(string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
        await _toServer.WriteAsync(bytes);
        await _toServer.FlushAsync();
    }

    public Task NotifyAsync(string method, JsonObject? parameters = null)
    {
        JsonObject message = new() { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
            message["params"] = parameters;
        return SendRawAsync(message.ToJsonString());
    }

    /// <summary>Sends a request and returns the whole response message (result or error).</summary>
    public async Task<JsonObject> RequestAsync(string method, JsonObject? parameters = null, JsonNode? id = null,
        TimeSpan? timeout = null)
    {
        id ??= JsonValue.Create(Interlocked.Increment(ref _nextId));
        TaskCompletionSource<JsonObject> response = Expect(id);
        JsonObject message = new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["method"] = method };
        if (parameters is not null)
            message["params"] = parameters;
        await SendRawAsync(message.ToJsonString());
        return await response.Task.WaitAsync(timeout ?? DefaultTimeout);
    }

    /// <summary>Registers interest in the response to <paramref name="id"/> before the request is sent.</summary>
    public TaskCompletionSource<JsonObject> Expect(JsonNode id)
    {
        TaskCompletionSource<JsonObject> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id.ToJsonString()] = response;
        return response;
    }

    /// <summary>The next response that carries no id (the answer to a message too broken to have one).</summary>
    public Task<JsonObject> ExpectAnonymousAsync()
    {
        TaskCompletionSource<JsonObject> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending["null"] = response;
        return response.Task.WaitAsync(DefaultTimeout);
    }

    public async Task<JsonObject> InitializeAsync(string protocolVersion = "2025-11-25")
    {
        JsonObject response = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = protocolVersion,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "froglet-mcp-tests", ["version"] = "1.0" },
        });
        await NotifyAsync("notifications/initialized");
        return (JsonObject)response["result"]!;
    }

    /// <summary>Calls a tool and returns its <c>CallToolResult</c>; fails on a JSON-RPC error.</summary>
    public async Task<JsonObject> CallToolAsync(string name, JsonObject? arguments = null, TimeSpan? timeout = null)
    {
        JsonObject response = await RequestAsync("tools/call", new JsonObject
        {
            ["name"] = name,
            ["arguments"] = arguments ?? new JsonObject(),
        }, timeout: timeout);
        if (response["error"] is { } error)
            throw new InvalidOperationException($"tools/call {name} failed: {error.ToJsonString()}");
        return (JsonObject)response["result"]!;
    }

    /// <summary>The <c>structuredContent</c> of a successful tool call.</summary>
    public async Task<JsonObject> CallToolStructuredAsync(string name, JsonObject? arguments = null)
    {
        JsonObject result = await CallToolAsync(name, arguments);
        if (result["isError"]?.GetValue<bool>() == true)
            throw new InvalidOperationException($"{name} reported an error: {result["content"]![0]!["text"]}");
        return (JsonObject)result["structuredContent"]!;
    }

    /// <summary>Waits until a notification matching <paramref name="match"/> has arrived.</summary>
    public async Task<JsonObject> WaitForNotificationAsync(Func<JsonObject, bool> match, TimeSpan? timeout = null)
    {
        using CancellationTokenSource limit = new(timeout ?? DefaultTimeout);
        while (true)
        {
            JsonObject? found = Notifications.FirstOrDefault(match);
            if (found is not null)
                return found;
            await _notified.WaitAsync(limit.Token);
        }
    }

    private async Task ReadLoop()
    {
        while (await _fromServer.ReadLineAsync() is { } line)
        {
            JsonObject? message;
            try
            {
                message = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException)
            {
                message = null;
            }
            if (message is null)
            {
                lock (_unparsed)
                    _unparsed.Add(line);
                continue;
            }

            if (message.ContainsKey("method"))
            {
                lock (_notifications)
                    _notifications.Add(message);
                _notified.Release();
                continue;
            }

            string key = message["id"]?.ToJsonString() ?? "null";
            if (_pending.TryRemove(key, out TaskCompletionSource<JsonObject>? waiting))
                waiting.TrySetResult(message);
            else if (_pending.TryRemove("null", out TaskCompletionSource<JsonObject>? anonymous))
                anonymous.TrySetResult(message);
        }
        foreach (TaskCompletionSource<JsonObject> waiting in _pending.Values)
            waiting.TrySetException(new EndOfStreamException("The server closed its output."));
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;
        await _close();
        await _reading.WaitAsync(DefaultTimeout);
        _process?.Dispose();
    }
}
