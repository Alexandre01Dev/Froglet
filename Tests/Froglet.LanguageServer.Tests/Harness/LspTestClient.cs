using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>
/// A minimal LSP client that drives the real server executable over stdio.
/// </summary>
/// <remarks>
/// This is the proof vehicle for the whole language server: every feature is exercised by
/// sending real JSON-RPC and asserting on the real response, with no in-process shortcut that
/// could hide a protocol-level mistake.
/// </remarks>
public sealed class LspTestClient : IAsyncDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Process _process;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly ConcurrentQueue<JsonDocument> _notifications = new();
    private readonly ConcurrentQueue<JsonElement> _notificationHistory = new();
    private readonly ConcurrentQueue<JsonElement> _serverRequests = new();
    private readonly SemaphoreSlim _notificationSignal = new(0);
    private readonly List<JsonDocument> _ownedDocuments = [];
    private readonly StringBuilder _standardError = new();
    private readonly Task _readerTask;
    private readonly CancellationTokenSource _shutdown = new();

    private int _nextRequestId = 1;
    private bool _disposed;

    private LspTestClient(Process process)
    {
        _process = process;
        _input = process.StandardInput.BaseStream;
        _output = process.StandardOutput.BaseStream;

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (_standardError)
                    _standardError.AppendLine(e.Data);
            }
        };
        process.BeginErrorReadLine();

        _readerTask = Task.Run(ReadLoopAsync);
    }

    /// <summary>Everything the server wrote to standard error so far — useful in assertions.</summary>
    public string StandardError
    {
        get
        {
            lock (_standardError)
                return _standardError.ToString();
        }
    }

    /// <summary>The <c>result</c> of the <c>initialize</c> response, once the handshake ran.</summary>
    public JsonElement InitializeResult { get; private set; }

    /// <summary>The server's process id, for inspecting what it loaded and started.</summary>
    public int ProcessId => _process.Id;

    /// <summary>Starts the server executable with stdio redirected.</summary>
    public static LspTestClient Start(params string[] extraArguments) => StartIn(RepositoryLayout.Root, extraArguments);

    /// <summary>
    /// Starts the server in <paramref name="workingDirectory"/>, as an editor that starts it in the opened folder does
    /// (JetBrains sets the project folder as the working directory).
    /// </summary>
    public static LspTestClient StartIn(string workingDirectory, params string[] extraArguments)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };

        startInfo.ArgumentList.Add(RepositoryLayout.ServerAssemblyPath);
        startInfo.ArgumentList.Add("--stdio");
        foreach (string argument in extraArguments)
            startInfo.ArgumentList.Add(argument);

        Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the language server process.");

        return new LspTestClient(process);
    }

    /// <summary>Performs <c>initialize</c> + <c>initialized</c> and returns the server capabilities.</summary>
    public async Task<JsonElement> InitializeAsync(string? rootPath = null, JsonObject? capabilities = null)
    {
        JsonObject parameters = new()
        {
            ["processId"] = Environment.ProcessId,
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "froglet-lsp-tests",
                ["version"] = "1.0.0",
            },
            ["locale"] = "fr",
            ["capabilities"] = capabilities ?? DefaultClientCapabilities(),
        };

        if (rootPath is not null)
        {
            parameters["rootUri"] = DocumentUri.FromPath(rootPath);
            parameters["workspaceFolders"] = new JsonArray
            {
                new JsonObject
                {
                    ["uri"] = DocumentUri.FromPath(rootPath),
                    ["name"] = Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar)),
                },
            };
        }

        InitializeResult = await RequestAsync("initialize", parameters);
        await NotifyAsync("initialized", new JsonObject());
        return InitializeResult.GetProperty("capabilities");
    }

    /// <summary>Client capabilities of a modern editor, kept deliberately ordinary.</summary>
    public static JsonObject DefaultClientCapabilities() => new()
    {
        ["general"] = new JsonObject
        {
            ["positionEncodings"] = new JsonArray { "utf-16" },
        },
        ["textDocument"] = new JsonObject
        {
            ["synchronization"] = new JsonObject
            {
                ["dynamicRegistration"] = false,
                ["didSave"] = true,
            },
            ["publishDiagnostics"] = new JsonObject { ["relatedInformation"] = true },
            ["completion"] = new JsonObject
            {
                ["completionItem"] = new JsonObject { ["snippetSupport"] = false },
            },
            ["hover"] = new JsonObject
            {
                ["contentFormat"] = new JsonArray { "markdown", "plaintext" },
            },
            ["definition"] = new JsonObject { ["linkSupport"] = false },
            ["documentSymbol"] = new JsonObject { ["hierarchicalDocumentSymbolSupport"] = true },
        },
        ["workspace"] = new JsonObject
        {
            ["workspaceFolders"] = true,
            ["configuration"] = true,
        },
    };

    /// <summary>
    /// How long a request or a notification may take before the harness calls it a failure.
    /// </summary>
    /// <remarks>
    /// Generous on purpose. This is not the latency budget — that is measured separately, by
    /// the server itself, in <c>froglet/introspect/analysis</c>. This is only the point at which
    /// a hung server should be reported instead of hanging the suite, and setting it tight buys
    /// nothing except flaky failures on a loaded machine.
    /// </remarks>
    public const int DefaultTimeoutMilliseconds = 90_000;

    /// <summary>Sends a request and waits for its response, failing on a JSON-RPC error.</summary>
    public async Task<JsonElement> RequestAsync(
        string method, JsonNode? parameters, int timeoutMilliseconds = DefaultTimeoutMilliseconds)
    {
        int id = Interlocked.Increment(ref _nextRequestId);
        TaskCompletionSource<JsonElement> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;

        JsonObject message = new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
            message["params"] = parameters;

        await SendAsync(message);

        Task finished = await Task.WhenAny(
            completion.Task,
            Task.Delay(timeoutMilliseconds, _shutdown.Token));

        if (finished != completion.Task)
        {
            throw new TimeoutException(
                $"No response to '{method}' within {timeoutMilliseconds} ms.{Environment.NewLine}" +
                $"Server stderr:{Environment.NewLine}{StandardError}");
        }

        return await completion.Task;
    }

    /// <summary>Sends a notification (no response expected).</summary>
    public async Task NotifyAsync(string method, JsonNode? parameters)
    {
        JsonObject message = new()
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
        };
        if (parameters is not null)
            message["params"] = parameters;

        await SendAsync(message);
    }

    /// <summary>
    /// Waits for the next notification with the given method that satisfies
    /// <paramref name="predicate"/>, discarding non-matching ones.
    /// </summary>
    public async Task<JsonElement> WaitForNotificationAsync(
        string method,
        Func<JsonElement, bool>? predicate = null,
        int timeoutMilliseconds = DefaultTimeoutMilliseconds)
    {
        using CancellationTokenSource timeout = new(timeoutMilliseconds);
        List<JsonDocument> skipped = [];

        try
        {
            while (true)
            {
                await _notificationSignal.WaitAsync(timeout.Token);
                if (!_notifications.TryDequeue(out JsonDocument? document))
                    continue;

                JsonElement root = document.RootElement;
                if (root.TryGetProperty("method", out JsonElement methodElement)
                    && methodElement.GetString() == method)
                {
                    JsonElement parameters = root.TryGetProperty("params", out JsonElement p)
                        ? p
                        : default;

                    if (predicate is null || predicate(parameters))
                    {
                        lock (_ownedDocuments)
                            _ownedDocuments.Add(document);
                        return parameters;
                    }
                }

                skipped.Add(document);
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException(
                $"No '{method}' notification within {timeoutMilliseconds} ms. " +
                $"Saw: {string.Join(", ", skipped.Select(Describe))}." +
                $"{Environment.NewLine}Server stderr:{Environment.NewLine}{StandardError}");
        }
        finally
        {
            lock (_ownedDocuments)
                _ownedDocuments.AddRange(skipped);
        }
    }

    /// <summary>A skipped notification as a timeout names it: its method, and the document it was about if any.</summary>
    private static string Describe(JsonDocument document)
    {
        JsonElement root = document.RootElement;
        string method = root.GetProperty("method").GetString() ?? "?";
        return root.TryGetProperty("params", out JsonElement parameters)
               && parameters.ValueKind == JsonValueKind.Object
               && parameters.TryGetProperty("uri", out JsonElement uri)
            ? $"{method} ({uri.GetString()}: {parameters})"
            : method;
    }

    /// <summary>The requests the server sent for one method (client/registerCapability, ...), in order.</summary>
    public IReadOnlyList<JsonElement> GetServerRequests(string method) => _serverRequests
        .Where(root => root.TryGetProperty("method", out JsonElement name) && name.GetString() == method)
        .ToArray();

    /// <summary>Returns a snapshot of notifications received for one method, including consumed ones.</summary>
    public IReadOnlyList<JsonElement> GetNotificationHistory(string method) => _notificationHistory
        .Where(root => root.TryGetProperty("method", out JsonElement name) && name.GetString() == method)
        .Select(root => root.TryGetProperty("params", out JsonElement parameters)
            ? parameters.Clone()
            : default)
        .ToArray();

    /// <summary>Drops any notification received so far, so a later wait cannot match a stale one.</summary>
    public void DrainNotifications()
    {
        while (_notifications.TryDequeue(out JsonDocument? document))
        {
            _notificationSignal.Wait(0);
            lock (_ownedDocuments)
                _ownedDocuments.Add(document);
        }
    }

    /// <summary>Runs the <c>shutdown</c>/<c>exit</c> sequence and waits for the process to end.</summary>
    public async Task<int> ShutdownAsync(int timeoutMilliseconds = 15_000)
    {
        await RequestAsync("shutdown", null);
        await NotifyAsync("exit", null);

        using CancellationTokenSource timeout = new(timeoutMilliseconds);
        try
        {
            await _process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException(
                $"The server did not exit within {timeoutMilliseconds} ms after 'exit'." +
                $"{Environment.NewLine}Server stderr:{Environment.NewLine}{StandardError}");
        }

        return _process.ExitCode;
    }

    private async Task SendAsync(JsonObject message)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, SerializerOptions);
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");

        await _writeGate.WaitAsync();
        try
        {
            await _input.WriteAsync(header);
            await _input.WriteAsync(payload);
            await _input.FlushAsync();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                byte[]? payload = await ReadMessageAsync();
                if (payload is null)
                    break;

                JsonDocument document = JsonDocument.Parse(payload);
                JsonElement root = document.RootElement;

                if (root.TryGetProperty("id", out JsonElement idElement)
                    && root.TryGetProperty("method", out JsonElement serverMethod))
                {
                    // A request from the server. Answering null keeps the server moving; the
                    // tests never depend on a richer reply.
                    _serverRequests.Enqueue(root.Clone());
                    await RespondAsync(idElement, serverMethod.GetString());
                    document.Dispose();
                    continue;
                }

                if (root.TryGetProperty("id", out idElement) && idElement.ValueKind == JsonValueKind.Number)
                {
                    int id = idElement.GetInt32();
                    if (_pending.TryRemove(id, out TaskCompletionSource<JsonElement>? completion))
                    {
                        lock (_ownedDocuments)
                            _ownedDocuments.Add(document);

                        if (root.TryGetProperty("error", out JsonElement error))
                        {
                            completion.SetException(new InvalidOperationException(
                                $"JSON-RPC error: {error.GetRawText()}"));
                        }
                        else
                        {
                            completion.SetResult(root.TryGetProperty("result", out JsonElement result)
                                ? result
                                : default);
                        }

                        continue;
                    }

                    document.Dispose();
                    continue;
                }

                _notificationHistory.Enqueue(root.Clone());
                _notifications.Enqueue(document);
                _notificationSignal.Release();
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The process ended; pending requests fail through their timeout.
        }
        finally
        {
            foreach (TaskCompletionSource<JsonElement> completion in _pending.Values)
            {
                completion.TrySetException(new InvalidOperationException(
                    $"The server closed its output before answering.{Environment.NewLine}" +
                    $"Server stderr:{Environment.NewLine}{StandardError}"));
            }
        }
    }

    private async Task RespondAsync(JsonElement idElement, string? method)
    {
        JsonObject response = new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idElement.ValueKind == JsonValueKind.Number
                ? JsonValue.Create(idElement.GetInt32())
                : JsonValue.Create(idElement.GetString()),
            ["result"] = method == "workspace/configuration" ? new JsonArray { null } : null,
        };

        try
        {
            await SendAsync(response);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // Racing with shutdown.
        }
    }

    private async Task<byte[]?> ReadMessageAsync()
    {
        int contentLength = -1;
        List<byte> headerLine = [];

        while (true)
        {
            int b = await ReadByteAsync();
            if (b < 0)
                return null;

            if (b == '\r')
            {
                int next = await ReadByteAsync();
                if (next < 0)
                    return null;
                if (next != '\n')
                    throw new InvalidDataException("Malformed LSP header: CR not followed by LF.");

                if (headerLine.Count == 0)
                    break;

                string line = Encoding.ASCII.GetString(headerLine.ToArray());
                headerLine.Clear();

                const string lengthPrefix = "Content-Length:";
                if (line.StartsWith(lengthPrefix, StringComparison.OrdinalIgnoreCase))
                    contentLength = int.Parse(line[lengthPrefix.Length..].Trim());

                continue;
            }

            headerLine.Add((byte)b);
        }

        if (contentLength < 0)
            throw new InvalidDataException("LSP message without Content-Length.");

        byte[] payload = new byte[contentLength];
        int read = 0;
        while (read < contentLength)
        {
            int count = await _output.ReadAsync(payload.AsMemory(read, contentLength - read));
            if (count == 0)
                return null;
            read += count;
        }

        return payload;
    }

    private async Task<int> ReadByteAsync()
    {
        byte[] one = new byte[1];
        int count = await _output.ReadAsync(one.AsMemory(0, 1));
        return count == 0 ? -1 : one[0];
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        await _shutdown.CancelAsync();

        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }

        try
        {
            await _readerTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            // Nothing further to do; the process is dead.
        }

        lock (_ownedDocuments)
        {
            foreach (JsonDocument document in _ownedDocuments)
                document.Dispose();
            _ownedDocuments.Clear();
        }

        while (_notifications.TryDequeue(out JsonDocument? pending))
            pending.Dispose();

        _process.Dispose();
        _shutdown.Dispose();
        _writeGate.Dispose();
        _notificationSignal.Dispose();
    }
}
