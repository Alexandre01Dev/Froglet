using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Http;

/// <summary>
/// The <c>http</c> native module: a small HTTP/1.1 server whose routes are Froglet functions.
/// </summary>
/// <remarks>
/// <para>
/// Sockets are served on thread-pool threads, and Froglet code runs only on the thread that drains
/// <see cref="Scheduler"/>: a request read off the wire is posted there, its handler runs there, and the answer is
/// handed back to the connection that waits for it. Nothing on a socket thread ever touches the runtime.
/// </para>
/// <para>
/// A host therefore wires three things: the scheduler it drains, the runtime that built the handlers
/// (<see cref="AttachRuntime"/>), and a loop that keeps draining while <see cref="IsServing"/> holds.
/// </para>
/// </remarks>
public sealed class HttpFletModule : IFletModule, IDisposable
{
    public const string ServerType = "HttpServer";
    public const string RequestType = "HttpRequest";
    public const string ResponseType = "HttpResponse";

    private const string HandlerType = "fun(HttpRequest, HttpResponse): Void";
    private const string InvalidArgument = "FLET3002";
    private const string ListenFailed = "FLET3201";
    private const string ExchangeFinished = "FLET3202";

    private static readonly string[] FramingHeaders =
        ["content-length", "transfer-encoding", "connection", "keep-alive", "upgrade", "te", "trailer"];

    private readonly object _gate = new();
    private readonly Dictionary<long, FletHttpServer> _servers = [];
    private readonly Dictionary<long, HttpExchange> _exchanges = [];
    private readonly TextWriter? _log;
    private long _nextHandle;
    private long _nextIdentity = 1L << 48;
    private IFletCallbackInvoker? _runtime;
    private bool _disposed;

    /// <param name="scheduler">Where requests are posted; the host drains it on the thread that runs Froglet.</param>
    /// <param name="log">Where handler failures — and, with <see cref="LogRequests"/>, each request — are written.</param>
    /// <param name="limits">Request bounds; <see cref="HttpServerLimits.Default"/> when null.</param>
    public HttpFletModule(IFletScheduler scheduler, TextWriter? log = null, HttpServerLimits? limits = null)
    {
        Scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _log = log is null ? null : TextWriter.Synchronized(log);
        Limits = limits ?? HttpServerLimits.Default;
        Limits.Validate();
    }

    public FletModuleInfo Info { get; } = new("http", new Version(0, 1, 0), FletApiVersion.V1, "http.fleti",
        Capability: ProjectSystem.FletCapabilities.Net);

    /// <summary>The scheduler requests are posted to.</summary>
    public IFletScheduler Scheduler { get; }

    /// <summary>The bounds every server of this module enforces.</summary>
    public HttpServerLimits Limits { get; }

    /// <summary>
    /// A port the host imposes on every <c>listen</c> call, the way a platform hands an application its port.
    /// <c>0</c> asks the system for a free one, which is what tests want. Null keeps the port the script asked for.
    /// </summary>
    public int? PortOverride { get; set; }

    /// <summary>Writes one line per answered request to the log.</summary>
    public bool LogRequests { get; set; }

    /// <summary>The execution options handlers run with; null keeps the runtime's defaults.</summary>
    public FletExecutionOptions? HandlerExecutionOptions { get; set; }

    /// <summary>Whether any server of this module is accepting connections.</summary>
    public bool IsServing
    {
        get
        {
            lock (_gate)
            {
                return _servers.Values.Any(server => server.IsListening);
            }
        }
    }

    /// <summary>The endpoints the module's servers are bound to, in creation order.</summary>
    public IReadOnlyList<IPEndPoint> Endpoints
    {
        get
        {
            lock (_gate)
            {
                return _servers.OrderBy(pair => pair.Key)
                    .Select(pair => pair.Value.Endpoint)
                    .OfType<IPEndPoint>()
                    .ToArray();
            }
        }
    }

    /// <summary>
    /// Hands the module the runtime that built the route handlers. Required before the scheduler is drained:
    /// a request answered without one gets a 500.
    /// </summary>
    public void AttachRuntime(IFletCallbackInvoker runtime) =>
        Volatile.Write(ref _runtime, runtime ?? throw new ArgumentNullException(nameof(runtime)));

    /// <summary>Stops every server, from any thread. A loop waiting on <see cref="IsServing"/> is woken.</summary>
    public void StopAll()
    {
        FletHttpServer[] servers;
        lock (_gate)
        {
            servers = _servers.Values.ToArray();
        }

        bool stoppedAny = false;
        foreach (FletHttpServer server in servers)
            stoppedAny |= server.Stop();
        if (stoppedAny)
            WakeScheduler();
    }

    /// <summary>Stops every server and answers the requests still waiting for the Froglet thread with 503.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        StopAll();
        FletHttpServer[] servers;
        lock (_gate)
        {
            servers = _servers.Values.ToArray();
        }

        foreach (FletHttpServer server in servers)
            server.AbandonOutstanding();
    }

    public void Register(FletModuleBuilder module)
    {
        RegisterServer(module);
        RegisterRequest(module);
        RegisterResponse(module);

        module.NativeFunction(
            "escapeHtml",
            1,
            1,
            EscapeHtml,
            functionInterface: new FletNativeFunctionInterface(
                "Escapes &, <, >, \" and ' so text can be placed inside HTML without changing its meaning.",
                FletTypeFacts.String,
                [Parameter("text", FletTypeFacts.String, "Text to escape, typically something a visitor sent.")]));
    }

    private void RegisterServer(FletModuleBuilder module)
    {
        module.NativeType(ServerType, "An HTTP/1.1 server whose routes are Froglet functions.");
        module.NativeConstructor(
            ServerType,
            0,
            0,
            CreateServer,
            constructorInterface: new FletNativeFunctionInterface(
                "Creates a server with no routes; call listen to start it.",
                ServerType,
                []));
        module.NativeMethod(ServerType, "get", 2, 2, (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                AddRoute(arguments[0], "GET", arguments[1], arguments[2]),
            memberInterface: Method(
                "Answers GET (and HEAD) requests whose path matches with handler.",
                FletTypeFacts.Void,
                Parameter("path", FletTypeFacts.String, "Route path such as /frogs/{name}."),
                Parameter("handler", HandlerType, "Function called with the request and its response.")));
        module.NativeMethod(ServerType, "post", 2, 2, (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                AddRoute(arguments[0], "POST", arguments[1], arguments[2]),
            memberInterface: Method(
                "Answers POST requests whose path matches with handler.",
                FletTypeFacts.Void,
                Parameter("path", FletTypeFacts.String, "Route path such as /echo."),
                Parameter("handler", HandlerType, "Function called with the request and its response.")));
        module.NativeMethod(ServerType, "route", 3, 3, Route,
            memberInterface: Method(
                "Answers requests with any method whose path matches with handler.",
                FletTypeFacts.Void,
                Parameter("method", FletTypeFacts.String, "HTTP method such as PUT or DELETE; case-insensitive."),
                Parameter("path", FletTypeFacts.String, "Route path such as /frogs/{name}."),
                Parameter("handler", HandlerType, "Function called with the request and its response.")));
        module.NativeMethod(ServerType, "notFound", 1, 1, NotFound,
            memberInterface: Method(
                "Answers requests no route matches; the response starts with status 404.",
                FletTypeFacts.Void,
                Parameter("handler", HandlerType, "Function called with the request and its response.")));
        module.NativeMethod(ServerType, "listen", 1, 2, Listen,
            memberInterface: Method(
                "Starts accepting connections; requests are answered while the host drains its scheduler.",
                FletTypeFacts.Void,
                Parameter("port", FletTypeFacts.Int, "TCP port, or 0 for any free port."),
                Parameter("address", FletTypeFacts.String,
                    "Address to bind: 127.0.0.1 by default; 0.0.0.0 exposes the server to the network.",
                    isOptional: true)));
        module.NativeMethod(ServerType, "stop", 0, 0, StopServer,
            memberInterface: Method(
                "Stops accepting connections. A response being written still goes out.",
                FletTypeFacts.Void));
        module.NativeProperty(ServerType, "port", ServerPort,
            memberInterface: Property("The bound TCP port, or 0 when not listening.", FletTypeFacts.Int));
        module.NativeProperty(ServerType, "url", ServerUrl,
            memberInterface: Property("The base URL, such as http://127.0.0.1:8080, or an empty String.",
                FletTypeFacts.String));
        module.NativeProperty(ServerType, "listening", ServerListening,
            memberInterface: Property("Whether the server is accepting connections.", FletTypeFacts.Bool));
    }

    private void RegisterRequest(FletModuleBuilder module)
    {
        module.NativeType(RequestType, "A request being answered; valid only inside its handler.");
        RequestProperty(module, "method", "The request method, such as GET or POST.", FletTypeFacts.String,
            exchange => FletValue.FromString(exchange.Head.Method));
        RequestProperty(module, "path", "The percent-decoded path, without the query string.", FletTypeFacts.String,
            exchange => FletValue.FromString(exchange.Head.Path));
        RequestProperty(module, "query", "Decoded query parameters by name; the first value wins.", FletTypeFacts.Map,
            exchange => exchange.Query ??= MakeMap(exchange.Head.Query));
        RequestProperty(module, "headers", "Header values by lowercased name; repeated fields are joined by ', '.",
            FletTypeFacts.Map, exchange => exchange.Headers ??= MakeMap(exchange.Head.HeaderMap));
        RequestProperty(module, "params", "Path parameters captured by the route, such as name for /frogs/{name}.",
            FletTypeFacts.Map, exchange => exchange.Params ??= MakeMap(exchange.Parameters));
        RequestProperty(module, "body", "The request body decoded as UTF-8.", FletTypeFacts.String,
            exchange => FletValue.FromString(Encoding.UTF8.GetString(exchange.Request.Body)));
        RequestProperty(module, "form",
            "Fields of an application/x-www-form-urlencoded body by name; empty for any other body.",
            FletTypeFacts.Map, exchange => exchange.Form ??= MakeMap(ParseForm(exchange)));
        module.NativeMethod(RequestType, "header", 1, 1, RequestHeader,
            memberInterface: Method(
                "Returns the value of a header, matched without regard to case, or null.",
                "String?",
                Parameter("name", FletTypeFacts.String, "Header name such as Content-Type.")));
    }

    private void RegisterResponse(FletModuleBuilder module)
    {
        module.NativeType(ResponseType, "The response to a request; valid only inside its handler.");
        module.NativeMethod(ResponseType, "status", 1, 1, SetStatus,
            memberInterface: Method(
                "Sets the status code (200 to 599) and returns this response.",
                ResponseType,
                Parameter("code", FletTypeFacts.Int, "Status code such as 201 or 404.")));
        module.NativeMethod(ResponseType, "header", 2, 2, SetHeader,
            memberInterface: Method(
                "Sets a response header and returns this response. Framing headers belong to the server.",
                ResponseType,
                Parameter("name", FletTypeFacts.String, "Header name such as Cache-Control."),
                Parameter("value", FletTypeFacts.String, "Header value; visible ASCII only.")));
        module.NativeMethod(ResponseType, "text", 1, 1, (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                SetTextBody(arguments, "text/plain; charset=utf-8"),
            memberInterface: Method(
                "Sends body as text/plain in UTF-8.",
                FletTypeFacts.Void,
                Parameter("body", FletTypeFacts.String, "Response text.")));
        module.NativeMethod(ResponseType, "html", 1, 1, (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                SetTextBody(arguments, "text/html; charset=utf-8"),
            memberInterface: Method(
                "Sends body as text/html in UTF-8. Escape visitor text with escapeHtml first.",
                FletTypeFacts.Void,
                Parameter("body", FletTypeFacts.String, "HTML document or fragment.")));
        module.NativeMethod(ResponseType, "json", 1, 1, SetJsonBody,
            memberInterface: Method(
                "Sends value encoded as JSON: a Map becomes an object, a List an array, a record an object.",
                FletTypeFacts.Void,
                Parameter("value", FletTypeFacts.Any, "Map, List, record, String, number, Bool or null.")));
    }

    private void RequestProperty(
        FletModuleBuilder module,
        string name,
        string summary,
        string typeName,
        Func<HttpExchange, FletValue> read) =>
        module.NativeProperty(
            RequestType,
            name,
            (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                TryGetExchange(arguments[0], RequestType, out HttpExchange? exchange, out FletCallResult failure)
                    ? FletCallResult.Success(read(exchange!))
                    : failure,
            memberInterface: Property(summary, typeName));

    // --- Dispatch, on the Froglet thread ------------------------------------------------------------------------

    /// <summary>Answers one request. Posted by a connection; runs where the host drains the scheduler.</summary>
    internal void Dispatch(FletHttpServer server, HttpPendingRequest request)
    {
        long started = Stopwatch.GetTimestamp();
        HttpResponseData response;
        try
        {
            response = server.Answer(request);
        }
        catch (Exception exception)
        {
            Log($"Internal error for {request.Head.Method} {request.Head.Target}: {exception.Message}");
            response = HttpResponseData.Text(500, "Internal server error.\n");
        }

        request.Completion.TrySetResult(response);
        if (LogRequests)
        {
            double milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Log(string.Create(CultureInfo.InvariantCulture,
                $"{request.Head.Method} {request.Head.Target} -> {response.Status} ({milliseconds:0.0} ms)"));
        }
    }

    /// <summary>Calls a handler with a fresh request and response, then reads back what it answered.</summary>
    internal HttpResponseData Invoke(
        FletHttpServer server,
        FletValue handler,
        HttpPendingRequest request,
        Dictionary<string, string> parameters,
        int defaultStatus)
    {
        IFletCallbackInvoker? runtime = Volatile.Read(ref _runtime);
        if (runtime is null)
        {
            Log("No Froglet runtime is attached to the http module; the request is answered 500.");
            return HttpResponseData.Text(500, "Internal server error.\n");
        }

        HttpExchange exchange = new(request, parameters, defaultStatus);
        long handle = NextHandle();
        lock (_gate)
        {
            _exchanges.Add(handle, exchange);
        }

        try
        {
            FletValue[] arguments =
            [
                FletValue.FromNativeObject(RequestType, handle),
                FletValue.FromNativeObject(ResponseType, handle)
            ];
            FletExecutionResult result = runtime.InvokeFunctionValue(handler, arguments, HandlerExecutionOptions);
            if (!result.IsSuccess)
            {
                Log($"Handler for {request.Head.Method} {request.Head.Path} failed: {result.Error}");
                return HttpResponseData.Text(500, "Internal server error.\n");
            }

            return exchange.ToResponse();
        }
        finally
        {
            lock (_gate)
            {
                _exchanges.Remove(handle);
            }
        }
    }

    // --- HttpServer -----------------------------------------------------------------------------------------------

    private FletCallResult CreateServer(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (_disposed)
            return FletCallResult.Failure(ListenFailed, "The http module has been disposed.");
        long handle = NextHandle();
        lock (_gate)
        {
            _servers.Add(handle, new FletHttpServer(this, handle));
        }

        return FletCallResult.Success(FletValue.FromNativeObject(ServerType, handle));
    }

    private FletCallResult Route(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[1].Kind != FletValueKind.String || !HttpText.IsToken(arguments[1].AsString()))
            return FletCallResult.Failure(InvalidArgument, "route method must be an HTTP method name such as PUT.");
        return AddRoute(arguments[0], arguments[1].AsString().ToUpperInvariant(), arguments[2], arguments[3]);
    }

    private FletCallResult AddRoute(FletValue receiver, string method, FletValue path, FletValue handler)
    {
        if (!TryGetServer(receiver, out FletHttpServer? server, out FletCallResult failure))
            return failure;
        if (path.Kind != FletValueKind.String)
            return FletCallResult.Failure(InvalidArgument, "A route path must be a String.");
        HttpRoutePattern? pattern = HttpRoutePattern.TryParse(path.AsString(), out string error);
        if (pattern is null)
            return FletCallResult.Failure(InvalidArgument, error);
        if (!IsHandler(handler, out failure))
            return failure;

        server!.AddRoute(new HttpRoute(method, pattern, handler));
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult NotFound(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetServer(arguments[0], out FletHttpServer? server, out FletCallResult failure))
            return failure;
        if (!IsHandler(arguments[1], out failure))
            return failure;
        server!.NotFoundHandler = arguments[1];
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult Listen(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetServer(arguments[0], out FletHttpServer? server, out FletCallResult failure))
            return failure;
        if (arguments[1].Kind != FletValueKind.Integer || arguments[1].AsInteger() is < 0 or > 65535)
            return FletCallResult.Failure(InvalidArgument, "listen port must be an Int between 0 and 65535.");

        string addressText = "127.0.0.1";
        if (arguments.Length > 2)
        {
            if (arguments[2].Kind != FletValueKind.String)
                return FletCallResult.Failure(InvalidArgument, "listen address must be a String.");
            addressText = arguments[2].AsString();
        }

        IPAddress? address = string.Equals(addressText, "localhost", StringComparison.OrdinalIgnoreCase)
            ? IPAddress.Loopback
            : IPAddress.TryParse(addressText, out IPAddress? parsed) ? parsed : null;
        if (address is null)
        {
            return FletCallResult.Failure(
                InvalidArgument,
                $"listen address '{addressText}' is not an IP address such as 127.0.0.1 or 0.0.0.0.");
        }

        int port = PortOverride ?? (int)arguments[1].AsInteger();
        // The project's 'capability net' endpoints (FletRuntimeGrants); a port the host imposed is the host's choice,
        // so only the address is checked then.
        if (context.Host.Grants.CheckNet(addressText, PortOverride is null ? port : null) is { } refused)
            return FletCallResult.Failure(FletRuntimeGrants.RefusedCode, "listen refused: " + refused);
        try
        {
            server!.Listen(address, port);
        }
        catch (SocketException exception)
        {
            return FletCallResult.Failure(ListenFailed, $"Cannot listen on {addressText}:{port}: {exception.Message}");
        }
        catch (InvalidOperationException exception)
        {
            return FletCallResult.Failure(ListenFailed, exception.Message);
        }

        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult StopServer(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetServer(arguments[0], out FletHttpServer? server, out FletCallResult failure))
            return failure;
        if (server!.Stop())
            WakeScheduler();
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult ServerPort(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        TryGetServer(arguments[0], out FletHttpServer? server, out FletCallResult failure)
            ? FletCallResult.Success(FletValue.FromInteger(server!.Endpoint?.Port ?? 0))
            : failure;

    private FletCallResult ServerUrl(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        TryGetServer(arguments[0], out FletHttpServer? server, out FletCallResult failure)
            ? FletCallResult.Success(FletValue.FromString(
                server!.Endpoint is { } endpoint ? FletHttpServer.Describe(endpoint) : string.Empty))
            : failure;

    private FletCallResult ServerListening(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        TryGetServer(arguments[0], out FletHttpServer? server, out FletCallResult failure)
            ? FletCallResult.Success(FletValue.FromBoolean(server!.IsListening))
            : failure;

    // --- HttpRequest ----------------------------------------------------------------------------------------------

    private FletCallResult RequestHeader(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetExchange(arguments[0], RequestType, out HttpExchange? exchange, out FletCallResult failure))
            return failure;
        if (arguments[1].Kind != FletValueKind.String)
            return FletCallResult.Failure(InvalidArgument, "header expects a String name.");
        string? value = exchange!.Head.Header(arguments[1].AsString().ToLowerInvariant());
        return FletCallResult.Success(value is null ? FletValue.Null : FletValue.FromString(value));
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseForm(HttpExchange exchange)
    {
        if (HttpText.MediaType(exchange.Head.Header("content-type")) != "application/x-www-form-urlencoded")
            return [];
        // An undecodable form is the client's mistake, not the script's: the handler sees no fields.
        return HttpText.TryParseForm(Encoding.UTF8.GetString(exchange.Request.Body), out List<KeyValuePair<string, string>> pairs)
            ? pairs
            : [];
    }

    // --- HttpResponse ---------------------------------------------------------------------------------------------

    private FletCallResult SetStatus(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetExchange(arguments[0], ResponseType, out HttpExchange? exchange, out FletCallResult failure))
            return failure;
        if (arguments[1].Kind != FletValueKind.Integer || arguments[1].AsInteger() is < 200 or > 599)
            return FletCallResult.Failure(InvalidArgument, "status expects an Int between 200 and 599.");
        exchange!.Status = (int)arguments[1].AsInteger();
        return FletCallResult.Success(arguments[0]);
    }

    private FletCallResult SetHeader(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetExchange(arguments[0], ResponseType, out HttpExchange? exchange, out FletCallResult failure))
            return failure;
        if (arguments[1].Kind != FletValueKind.String || !HttpText.IsToken(arguments[1].AsString()))
            return FletCallResult.Failure(InvalidArgument, "header name must be an HTTP token such as Cache-Control.");
        if (arguments[2].Kind != FletValueKind.String || !HttpText.IsSafeHeaderValue(arguments[2].AsString()))
        {
            return FletCallResult.Failure(
                InvalidArgument,
                "header value must be a String of visible ASCII characters, without line breaks.");
        }

        string name = arguments[1].AsString();
        if (FramingHeaders.Contains(name.ToLowerInvariant()))
        {
            return FletCallResult.Failure(
                InvalidArgument,
                $"The server sets '{name}' itself; a handler cannot override message framing.");
        }

        exchange!.SetHeader(name, arguments[2].AsString());
        return FletCallResult.Success(arguments[0]);
    }

    private FletCallResult SetTextBody(ReadOnlySpan<FletValue> arguments, string contentType)
    {
        if (!TryGetExchange(arguments[0], ResponseType, out HttpExchange? exchange, out FletCallResult failure))
            return failure;
        if (arguments[1].Kind != FletValueKind.String)
            return FletCallResult.Failure(InvalidArgument, "The response body must be a String.");
        exchange!.SetBody(Encoding.UTF8.GetBytes(arguments[1].AsString()), contentType);
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult SetJsonBody(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryGetExchange(arguments[0], ResponseType, out HttpExchange? exchange, out FletCallResult failure))
            return failure;
        if (!HttpJson.TryEncode(arguments[1], out byte[] json, out string error))
            return FletCallResult.Failure(InvalidArgument, error);
        exchange!.SetBody(json, "application/json; charset=utf-8");
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult EscapeHtml(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        arguments[0].Kind == FletValueKind.String
            ? FletCallResult.Success(FletValue.FromString(HttpText.EscapeHtml(arguments[0].AsString())))
            : FletCallResult.Failure(InvalidArgument, "escapeHtml expects a String.");

    // --- Handles --------------------------------------------------------------------------------------------------

    private bool TryGetServer(FletValue value, out FletHttpServer? server, out FletCallResult failure)
    {
        server = null;
        failure = default;
        if (value.Kind == FletValueKind.NativeObject &&
            string.Equals(value.NativeTypeName, ServerType, StringComparison.Ordinal))
        {
            lock (_gate)
            {
                if (_servers.TryGetValue(value.AsNativeHandle(), out server))
                    return true;
            }
        }

        failure = FletCallResult.Failure(InvalidArgument, "Expected an HttpServer created by this host.");
        return false;
    }

    private bool TryGetExchange(FletValue value, string typeName, out HttpExchange? exchange, out FletCallResult failure)
    {
        exchange = null;
        failure = default;
        if (value.Kind != FletValueKind.NativeObject ||
            !string.Equals(value.NativeTypeName, typeName, StringComparison.Ordinal))
        {
            failure = FletCallResult.Failure(InvalidArgument, $"Expected an {typeName}.");
            return false;
        }

        lock (_gate)
        {
            if (_exchanges.TryGetValue(value.AsNativeHandle(), out exchange))
                return true;
        }

        failure = FletCallResult.Failure(
            ExchangeFinished,
            $"This {typeName} belongs to a request that has already been answered; " +
            "use it only inside its handler.");
        return false;
    }

    private static bool IsHandler(FletValue handler, out FletCallResult failure)
    {
        failure = default;
        if (handler.Kind == FletValueKind.Function && handler.AsClosure().Function.ParameterCount == 2)
            return true;
        failure = FletCallResult.Failure(
            InvalidArgument,
            "A route handler must be a function taking (request: HttpRequest, response: HttpResponse).");
        return false;
    }

    private FletValue MakeMap(IEnumerable<KeyValuePair<string, string>> entries) =>
        FletValue.FromMap(new FletMap(
            Interlocked.Increment(ref _nextIdentity),
            entries.Select(entry => new KeyValuePair<FletValue, FletValue>(
                FletValue.FromString(entry.Key),
                FletValue.FromString(entry.Value)))));

    private long NextHandle() => Interlocked.Increment(ref _nextHandle);

    private void WakeScheduler() => Scheduler.Post(static () => { });

    private void Log(string line) => _log?.WriteLine(line);

    private static FletNativeMemberInterface Property(string summary, string returnTypeName) =>
        new(summary, returnTypeName);

    private static FletNativeMemberInterface Method(
        string summary,
        string returnTypeName,
        params FletNativeParameterInfo[] parameters) =>
        new(summary, returnTypeName, parameters);

    private static FletNativeParameterInfo Parameter(
        string name,
        string typeName,
        string description,
        bool isOptional = false) =>
        new(name, typeName, isOptional, description);
}

/// <summary>The state one handler call reads and writes: its request, and the response it is building.</summary>
internal sealed class HttpExchange(HttpPendingRequest request, Dictionary<string, string> parameters, int status)
{
    private readonly List<KeyValuePair<string, string>> _headers = [];
    private byte[] _body = [];

    public HttpPendingRequest Request { get; } = request;

    public HttpRequestHead Head => Request.Head;

    public Dictionary<string, string> Parameters { get; } = parameters;

    public int Status { get; set; } = status;

    // Each map is built once per request, so a handler reading request.query twice sees one Map.
    public FletValue? Query { get; set; }

    public FletValue? Headers { get; set; }

    public FletValue? Params { get; set; }

    public FletValue? Form { get; set; }

    public void SetHeader(string name, string value)
    {
        // Set-Cookie is the one header a response repeats rather than replaces.
        if (!string.Equals(name, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
            _headers.RemoveAll(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase));
        _headers.Add(new KeyValuePair<string, string>(name, value));
    }

    public void SetBody(byte[] body, string contentType)
    {
        _body = body;
        SetHeader("Content-Type", contentType);
    }

    public HttpResponseData ToResponse() => new()
    {
        Status = Status,
        Headers = _headers.ToArray(),
        Body = _body
    };
}
