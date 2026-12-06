using System.Net;
using System.Net.Sockets;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Http;

/// <summary>One registered route: a method, a path pattern and the Froglet function that answers it.</summary>
internal sealed record HttpRoute(string Method, HttpRoutePattern Pattern, FletValue Handler);

/// <summary>A request read off the wire, waiting for the Froglet thread to answer it.</summary>
internal sealed class HttpPendingRequest(HttpRequestHead head, byte[] body)
{
    public HttpRequestHead Head { get; } = head;

    public byte[] Body { get; } = body;

    public TaskCompletionSource<HttpResponseData> Completion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>
/// One <c>HttpServer</c> a script created. Its socket work — accepting, reading, writing — runs on thread-pool
/// threads; its routes are read, and its handlers called, only on the thread that drains the Froglet scheduler.
/// </summary>
internal sealed class FletHttpServer
{
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LingerTimeout = TimeSpan.FromSeconds(2);
    private const long MaxLingerBytes = 1024 * 1024;
    private readonly HttpFletModule _module;
    private readonly List<HttpRoute> _routes = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<HttpPendingRequest, byte> _outstanding =
        new(ReferenceEqualityComparer.Instance);
    private readonly object _gate = new();
    private Socket? _listener;
    private CancellationTokenSource? _shutdown;
    private SemaphoreSlim? _connectionSlots;
    private IPEndPoint? _endpoint;
    private int _pendingRequests;

    public FletHttpServer(HttpFletModule module, long handle)
    {
        _module = module;
        Handle = handle;
    }

    public long Handle { get; }

    public FletValue NotFoundHandler { get; set; } = FletValue.Null;

    /// <summary>The bound endpoint while listening.</summary>
    public IPEndPoint? Endpoint
    {
        get
        {
            lock (_gate)
            {
                return _endpoint;
            }
        }
    }

    public bool IsListening => Endpoint is not null;

    public void AddRoute(HttpRoute route) => _routes.Add(route);

    /// <summary>Binds and starts accepting. Throws <see cref="SocketException"/> when the address is taken.</summary>
    public IPEndPoint Listen(IPAddress address, int port)
    {
        lock (_gate)
        {
            if (_endpoint is not null)
                throw new InvalidOperationException($"This HttpServer already listens on {Describe(_endpoint)}.");

            Socket listener = new(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                if (address.Equals(IPAddress.IPv6Any))
                    listener.DualMode = true;
                listener.Bind(new IPEndPoint(address, port));
                listener.Listen(backlog: 512);
            }
            catch
            {
                listener.Dispose();
                throw;
            }

            _listener = listener;
            _shutdown = new CancellationTokenSource();
            _connectionSlots = new SemaphoreSlim(_module.Limits.MaxConnections);
            _endpoint = (IPEndPoint)listener.LocalEndPoint!;
            CancellationToken token = _shutdown.Token;
            SemaphoreSlim slots = _connectionSlots;
            // The loop takes the token and returns on it; a token on Task.Run would only skip a loop that returns at once.
            _ = Task.Run(() => AcceptLoopAsync(listener, slots, token), CancellationToken.None);
            return _endpoint;
        }
    }

    /// <summary>Stops accepting and closes idle connections. Safe from any thread, and more than once.</summary>
    public bool Stop()
    {
        Socket? listener;
        CancellationTokenSource? shutdown;
        lock (_gate)
        {
            if (_endpoint is null)
                return false;
            listener = _listener;
            shutdown = _shutdown;
            _listener = null;
            _shutdown = null;
            _endpoint = null;
        }

        try
        {
            shutdown?.Cancel();
        }
        catch (AggregateException)
        {
            // A cancellation callback failed while unwinding a connection; the server is stopping regardless.
        }

        // The token source is cancelled, not disposed: connections still finishing link their timeouts to it,
        // and it holds no timer that would need releasing.
        listener?.Dispose();
        return true;
    }

    /// <summary>Routes a request and calls its handler. Runs on the Froglet thread only.</summary>
    public HttpResponseData Answer(HttpPendingRequest request)
    {
        HttpRequestHead head = request.Head;
        string method = head.Method == "HEAD" ? "GET" : head.Method;
        List<string>? allowed = null;
        foreach (HttpRoute route in _routes)
        {
            Dictionary<string, string>? parameters = route.Pattern.Match(head.PathSegments);
            if (parameters is null)
                continue;
            if (string.Equals(route.Method, method, StringComparison.Ordinal))
                return _module.Invoke(this, route.Handler, request, parameters, defaultStatus: 200);

            allowed ??= [];
            if (!allowed.Contains(route.Method))
                allowed.Add(route.Method);
        }

        if (allowed is not null)
        {
            if (allowed.Contains("GET"))
                allowed.Add("HEAD");
            return new HttpResponseData
            {
                Status = 405,
                Headers =
                [
                    new("Content-Type", "text/plain; charset=utf-8"),
                    new("Allow", string.Join(", ", allowed))
                ],
                Body = System.Text.Encoding.UTF8.GetBytes("Method not allowed for this address.\n")
            };
        }

        if (NotFoundHandler.Kind == FletValueKind.Function)
            return _module.Invoke(this, NotFoundHandler, request, [], defaultStatus: 404);
        return HttpResponseData.Text(404, "Not found.\n");
    }

    private async Task AcceptLoopAsync(Socket listener, SemaphoreSlim slots, CancellationToken shutdown)
    {
        while (!shutdown.IsCancellationRequested)
        {
            try
            {
                await slots.WaitAsync(shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            Socket client;
            try
            {
                client = await listener.AcceptAsync(shutdown).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or
                                                  SocketException)
            {
                slots.Release();
                if (shutdown.IsCancellationRequested)
                    return;
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await ServeConnectionAsync(client, shutdown).ConfigureAwait(false);
                }
                finally
                {
                    client.Dispose();
                    slots.Release();
                }
            }, CancellationToken.None); // always started: only it disposes the accepted socket and releases its slot
        }
    }

    private async Task ServeConnectionAsync(Socket client, CancellationToken shutdown)
    {
        client.NoDelay = true;
        HttpServerLimits limits = _module.Limits;
        await using NetworkStream stream = new(client, ownsSocket: false);
        HttpConnectionReader reader = new(stream, limits.MaxHeaderBytes);
        for (int served = 0; served < limits.MaxRequestsPerConnection; served++)
        {
            HttpRequestHead head;
            byte[] body;
            try
            {
                TimeSpan headTimeout = served == 0 || reader.HasBufferedData
                    ? limits.HeaderTimeout
                    : limits.KeepAliveTimeout;
                string? text;
                using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown))
                {
                    timeout.CancelAfter(headTimeout);
                    try
                    {
                        text = await reader.ReadHeadAsync(timeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!shutdown.IsCancellationRequested)
                    {
                        // Silence on an idle kept-alive connection is the normal way it ends; a request that was
                        // started and never finished deserves to hear why it is dropped.
                        if (served == 0 || reader.HasBufferedData)
                            await RefuseAsync(client, stream, HttpResponseData.Text(408, "Request timed out.\n", true)).ConfigureAwait(false);
                        return;
                    }
                }

                if (text is null)
                    return;
                head = HttpRequestParser.Parse(text, limits);
                if (head.ExpectContinue && head.ContentLength > 0)
                {
                    using CancellationTokenSource writeTimeout = new(WriteTimeout);
                    await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), writeTimeout.Token)
                        .ConfigureAwait(false);
                }

                using CancellationTokenSource bodyTimeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
                bodyTimeout.CancelAfter(limits.BodyTimeout);
                try
                {
                    body = await reader.ReadBodyAsync(head.ContentLength, bodyTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!shutdown.IsCancellationRequested)
                {
                    await RefuseAsync(client, stream, HttpResponseData.Text(408, "Request body timed out.\n", true)).ConfigureAwait(false);
                    return;
                }
            }
            catch (HttpProtocolException protocolError)
            {
                await RefuseAsync(client, stream, HttpResponseData.Text(
                    protocolError.Status,
                    ProtocolErrorText(protocolError.Status),
                    closeConnection: true)).ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or
                                                  ObjectDisposedException)
            {
                return;
            }

            HttpResponseData response = await DispatchAsync(new HttpPendingRequest(head, body)).ConfigureAwait(false);
            // A handler may stop its own server; the answer it wrote still goes out, on a closing connection.
            bool keepAlive = head.KeepAlive && !response.CloseConnection && !shutdown.IsCancellationRequested &&
                             served + 1 < limits.MaxRequestsPerConnection;
            try
            {
                byte[] bytes = response.Serialize(keepAlive, includeBody: head.Method != "HEAD");
                using CancellationTokenSource writeTimeout = new(WriteTimeout);
                await stream.WriteAsync(bytes, writeTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or
                                                  ObjectDisposedException)
            {
                return;
            }

            if (!keepAlive)
            {
                await CloseGracefullyAsync(client, stream).ConfigureAwait(false);
                return;
            }
        }
    }

    /// <summary>
    /// Hands a request to the Froglet thread and waits for its answer. The socket thread never touches the
    /// runtime: it posts the work and awaits a completion the Froglet thread sets.
    /// </summary>
    private async Task<HttpResponseData> DispatchAsync(HttpPendingRequest request)
    {
        if (Interlocked.Increment(ref _pendingRequests) > _module.Limits.MaxPendingRequests)
        {
            Interlocked.Decrement(ref _pendingRequests);
            return HttpResponseData.Text(503, "Server overloaded, try again later.\n", closeConnection: true);
        }

        _outstanding.TryAdd(request, 0);
        using CancellationTokenSource timer = new();
        try
        {
            _module.Scheduler.Post(() => _module.Dispatch(this, request));
            Task finished = await Task.WhenAny(
                request.Completion.Task,
                Task.Delay(_module.Limits.HandlerTimeout, timer.Token)).ConfigureAwait(false);
            if (finished == request.Completion.Task)
                return await request.Completion.Task.ConfigureAwait(false);
            return HttpResponseData.Text(503, "The server did not answer in time.\n", closeConnection: true);
        }
        finally
        {
            await timer.CancelAsync().ConfigureAwait(false);
            _outstanding.TryRemove(request, out _);
            Interlocked.Decrement(ref _pendingRequests);
        }
    }

    /// <summary>
    /// Answers every request still waiting for the Froglet thread with 503. For a host tearing down: once nobody
    /// drains the scheduler, those requests would otherwise wait out the handler timeout.
    /// </summary>
    public void AbandonOutstanding()
    {
        foreach (HttpPendingRequest request in _outstanding.Keys)
            request.Completion.TrySetResult(HttpResponseData.Text(503, "Server stopped.\n", closeConnection: true));
    }

    /// <summary>Writes a response the server decided on itself, then closes the connection gracefully.</summary>
    private static async Task RefuseAsync(Socket client, NetworkStream stream, HttpResponseData response)
    {
        await TryWriteAsync(stream, response).ConfigureAwait(false);
        await CloseGracefullyAsync(client, stream).ConfigureAwait(false);
    }

    private static async Task TryWriteAsync(NetworkStream stream, HttpResponseData response)
    {
        try
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
            await stream.WriteAsync(response.Serialize(keepAlive: false, includeBody: true), timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or
                                              ObjectDisposedException)
        {
            // The client is gone; there is nobody left to tell.
        }
    }

    /// <summary>
    /// Ends a connection without losing the response just written. Closing a socket whose receive buffer still
    /// holds unread request bytes makes the kernel send a reset, and a reset can destroy the response before the
    /// client reads it — exactly when the server refused a request too large to read. So the server half-closes,
    /// then reads and discards what the client still sends, briefly and boundedly, until the client closes too.
    /// </summary>
    private static async Task CloseGracefullyAsync(Socket client, NetworkStream stream)
    {
        TryShutdownSend(client);
        byte[] sink = new byte[4096];
        long drained = 0;
        using CancellationTokenSource linger = new(LingerTimeout);
        try
        {
            while (drained < MaxLingerBytes)
            {
                int read = await stream.ReadAsync(sink, linger.Token).ConfigureAwait(false);
                if (read == 0)
                    return;
                drained += read;
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or
                                              ObjectDisposedException)
        {
            // The client went away or kept talking too long; the connection closes either way.
        }
    }

    private static void TryShutdownSend(Socket client)
    {
        try
        {
            client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            // Already closed by the peer.
        }
    }

    private static string ProtocolErrorText(int status) => status switch
    {
        413 => "Request body too large.\n",
        417 => "Unsupported Expect header.\n",
        431 => "Request header fields too large.\n",
        501 => "Transfer-Encoding is not supported; send Content-Length.\n",
        505 => "HTTP version not supported.\n",
        _ => "Bad request.\n"
    };

    internal static string Describe(IPEndPoint endpoint) =>
        endpoint.AddressFamily == AddressFamily.InterNetworkV6
            ? $"http://[{endpoint.Address}]:{endpoint.Port}" // NOSONAR: names the address this plain-HTTP server listens on; https would be false
            : $"http://{endpoint.Address}:{endpoint.Port}"; // NOSONAR: names the address this plain-HTTP server listens on; https would be false
}
