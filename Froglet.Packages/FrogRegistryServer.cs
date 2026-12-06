using System.Net;
using System.Net.Sockets;
using System.Text;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>How a <see cref="FrogRegistryServer"/> guards publishing and bounds what one request may cost it.</summary>
public sealed class FrogRegistryServerOptions
{
    /// <summary>Publish attempts — accepted, refused or unauthenticated — one client address may make per <see cref="Window"/>.</summary>
    public int PublishAttemptsPerWindow { get; init; } = 10;

    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>The clock of the rate limiter.</summary>
    public Func<DateTimeOffset>? Clock { get; init; }

    /// <summary>
    /// The largest archive a publish may upload, refused with 413 before it is read when its length is announced,
    /// and as soon as it is passed when it is not. At most <see cref="FrogArchive.MaxArchiveBytes"/>, which every
    /// registry enforces anyway. Every other route takes no body at all.
    /// </summary>
    public long MaxPublishBytes { get; init; } = FrogArchive.MaxArchiveBytes;

    /// <summary>
    /// Every read needs a token (<c>--private</c>), even before any read token exists. Reads are private anyway as soon as
    /// a shared read token is given or <c>tokens.json</c> holds a token with the read scope.
    /// </summary>
    public bool Private { get; init; }

    /// <summary>The longest request target (path and query) served; longer ones get 414.</summary>
    public int MaxUrlLength { get; init; } = 2048;

    /// <summary>
    /// How long one request may take, from its headers to the last byte of its response — reading an upload included.
    /// Past it the connection is dropped, so a client that sends (or reads) a trickle cannot hold the server.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a client may take to send a request's headers. Applied by HTTP.sys on Windows only. .NET's own listener
    /// (Linux, macOS) refuses this setting (its HeaderWait throws PlatformNotSupportedException) and has a fixed
    /// inactivity timer instead: a connection silent for 90 s before its first request, or 15 s before a later one, is
    /// closed — but the timer restarts at every chunk received, so a client trickling its headers is bounded only by
    /// the listener's 64 KiB limit on a request head (400, connection closed), not by time. To bound that time on
    /// Linux or macOS, put the reverse proxy that serves TLS in front (its header timeout applies).
    /// </summary>
    public TimeSpan HeaderTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long an idle keep-alive connection is kept. Applied by HTTP.sys on Windows only. .NET's own listener
    /// (Linux, macOS) accepts the setting but never reads it; it closes a keep-alive connection idle for 15 s, a value
    /// that cannot be changed.
    /// </summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    internal void Validate()
    {
        if (MaxPublishBytes is <= 0 or > FrogArchive.MaxArchiveBytes)
            throw new ArgumentOutOfRangeException(nameof(MaxPublishBytes), MaxPublishBytes, $"Between 1 and {FrogArchive.MaxArchiveBytes} bytes.");
        if (MaxUrlLength < 64)
            throw new ArgumentOutOfRangeException(nameof(MaxUrlLength), MaxUrlLength, "At least 64 characters.");
        foreach ((string name, TimeSpan value) in new[]
                 {
                     (nameof(RequestTimeout), RequestTimeout), (nameof(HeaderTimeout), HeaderTimeout), (nameof(IdleTimeout), IdleTimeout)
                 })
        {
            if (value <= TimeSpan.Zero || value > TimeSpan.FromHours(1))
                throw new ArgumentOutOfRangeException(name, value, "Between zero (excluded) and one hour.");
        }
    }
}

/// <summary>
/// A self-hostable registry: serves a <see cref="FrogFolderRegistry"/> over the protocol documented
/// on <see cref="FrogHttpRegistry"/>. It has no dependency beyond the base library — start it with
/// <c>frog registry serve</c>, put it behind any reverse proxy for TLS, back up its folder.
/// </summary>
/// <remarks>
/// Publishing is open when the server has no token at all; otherwise it needs one: the shared <c>--token</c>
/// (anonymous: everyone holding it is one publisher) or a token of <c>tokens.json</c> (<see cref="FrogRegistryTokens"/>),
/// which publishes as its owner — the owner then owns the names it publishes first, and names one edit away from
/// someone else's are refused (<see cref="FrogFolderRegistry.PublishAsAsync"/>). Tokens are only ever held hashed.
/// Every publish attempt counts against the client's rate limit, before the token is even looked at.
/// </remarks>
public sealed class FrogRegistryServer : IAsyncDisposable
{
    private readonly FrogFolderRegistry _storage;
    private readonly FrogRegistryTokens? _sharedToken;
    private readonly FrogRegistryTokens? _sharedReadToken;
    private readonly FrogRateLimiter _publishLimiter;
    private readonly FrogRegistryServerOptions _options;
    private HttpListener _listener = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly object _tokenGate = new();
    private FrogRegistryTokens? _fileTokens;
    private DateTime _fileTokensStamp;
    private Task? _loop;

    /// <param name="storage">The folder the packages live in.</param>
    /// <param name="token">A shared publish token (<c>--token</c>): everyone holding it is one anonymous publisher.</param>
    /// <param name="options">Limits and the private mode.</param>
    /// <param name="readToken">A shared read token (<c>--read-token</c>): reads then need it or a token of tokens.json.</param>
    public FrogRegistryServer(FrogFolderRegistry storage, string? token = null, FrogRegistryServerOptions? options = null,
        string? readToken = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        // Hashed at once: the clear token is not kept, even in memory.
        _sharedToken = string.IsNullOrEmpty(token) ? null : FrogRegistryTokens.InMemory(token, owner: null);
        _sharedReadToken = string.IsNullOrEmpty(readToken)
            ? null
            : FrogRegistryTokens.InMemory(readToken, owner: null, FrogTokenScopes.Read);
        options ??= new FrogRegistryServerOptions();
        options.Validate();
        _options = options;
        _publishLimiter = new FrogRateLimiter(options.PublishAttemptsPerWindow, options.Window, options.Clock);
        FileTokens();
    }

    /// <summary>
    /// Whether publishing needs a token: <c>--token</c> or <c>--read-token</c> was given, or <c>tokens.json</c> holds a
    /// token of any scope — a registry with tokens never publishes anonymously.
    /// </summary>
    public bool RequiresToken => _sharedToken is not null || _sharedReadToken is not null || FileTokens().Count > 0;

    /// <summary>Whether reads need a token: <c>--private</c>, a shared read token, or a read token in <c>tokens.json</c>.</summary>
    public bool ReadsArePrivate => _options.Private || _sharedReadToken is not null || FileTokens().HasReadTokens;

    /// <summary>The tokens of <c>tokens.json</c>, reread when the file changes, so a token added while serving works at once.</summary>
    private FrogRegistryTokens FileTokens()
    {
        string path = Path.Combine(_storage.Root, FrogRegistryTokens.FileName);
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        lock (_tokenGate)
        {
            if (_fileTokens is null || stamp != _fileTokensStamp)
            {
                _fileTokens = FrogRegistryTokens.Load(_storage.Root);
                _fileTokensStamp = stamp;
            }
            return _fileTokens;
        }
    }

    /// <summary>The base URL clients use, once started.</summary>
    public Uri? Address { get; private set; }

    /// <summary>Called for every handled request: method, path, status. For the CLI's access log.</summary>
    public Action<string, string, int>? RequestLogged { get; set; }

    /// <summary>How many ports <see cref="Start"/> tries, when it picks one itself, before it gives up.</summary>
    internal const int PortAttempts = 32;

    /// <summary>Where port 0 gets its candidates; a test replaces it to stage a port taken under the server's feet.</summary>
    internal Func<int> CandidatePort { get; init; } = ProbeLoopbackPort;

    /// <summary>Starts listening on <paramref name="host"/>:<paramref name="port"/>; port 0 picks a free one.</summary>
    /// <remarks>
    /// <see cref="HttpListener"/> cannot bind port 0, so for port 0 a free port is probed and then bound. Two things
    /// used to make that fail now and then, on a machine running many servers at once (the test suites of several
    /// projects): the probe looked at 127.0.0.1 only, while <c>localhost</c> binds ::1 on macOS, so a port held by an
    /// IPv6 listener looked free; and any socket can take the port between the probe and the bind. The probe now
    /// checks both loopback addresses, and a port taken in between is skipped for the next candidate — the port
    /// was never the caller's choice. An explicit port is bound once and fails loudly, as before.
    /// </remarks>
    public void Start(string host = "localhost", int port = 0)
    {
        string prefixHost = host is "0.0.0.0" or "*" ? "+" : host;
        if (port != 0)
        {
            Listen(prefixHost, port);
        }
        else
        {
            for (int attempt = 1; ; attempt++)
            {
                port = CandidatePort();
                try
                {
                    Listen(prefixHost, port);
                    break;
                }
                catch (HttpListenerException) when (attempt < PortAttempts)
                {
                    // Taken between the probe and the bind (or held where the probe cannot see): try another.
                }
            }
        }
        Address = new Uri($"http://{(prefixHost == "+" ? "localhost" : host)}:{port}/"); // NOSONAR: HttpListener serves plain HTTP; TLS belongs to the reverse proxy in front (see the class summary)
        // Not _stopping.Token: the loop watches it itself, and DisposeAsync awaits the loop, which must not be cancelled unstarted.
        _loop = Task.Run(AcceptLoop, CancellationToken.None);
    }

    /// <summary>Binds a fresh listener: one whose <c>Start</c> failed is neither reused nor touched again.</summary>
    private void Listen(string prefixHost, int port)
    {
        HttpListener listener = new();
        listener.Prefixes.Add($"http://{prefixHost}:{port}/"); // NOSONAR: HttpListener serves plain HTTP; TLS belongs to the reverse proxy in front (see the class summary)
        ApplyTimeouts(listener.TimeoutManager);
        // A listener whose Start fails has already closed itself. It is not closed again here: in .NET's managed
        // HttpListener a close unregisters the prefixes, and to do so binds the port — the very one just refused.
        listener.Start();
        _listener.Close();
        _listener = listener;
    }

    /// <summary>
    /// The connection timeouts HTTP.sys applies on Windows. .NET's managed listener (Linux, macOS) cannot take them: its
    /// HeaderWait and EntityBody throw PlatformNotSupportedException, and its IdleConnection and DrainEntityBody are
    /// stored but never read. It has fixed bounds of its own instead (see <see cref="FrogRegistryServerOptions.HeaderTimeout"/>:
    /// 90 s / 15 s of silence, 64 KiB per request head), and <see cref="FrogRegistryServerOptions.RequestTimeout"/>
    /// bounds every request once its head is read, on every platform.
    /// </summary>
    private void ApplyTimeouts(HttpListenerTimeoutManager timeouts)
    {
        if (!OperatingSystem.IsWindows())
            return;
        timeouts.HeaderWait = _options.HeaderTimeout;
        timeouts.IdleConnection = _options.IdleTimeout;
        timeouts.EntityBody = _options.RequestTimeout;
        timeouts.DrainEntityBody = _options.HeaderTimeout;
    }

    /// <summary>
    /// A port free on both loopback addresses, since <c>localhost</c> may bind either: the system picks it on
    /// 127.0.0.1, and it is kept only if ::1 has it free too (when the machine has IPv6 loopback at all).
    /// </summary>
    internal static int ProbeLoopbackPort()
    {
        for (int attempt = 0; attempt < 64; attempt++)
        {
            TcpListener ipv4 = new(IPAddress.Loopback, 0);
            ipv4.Start();
            try
            {
                int port = ((IPEndPoint)ipv4.LocalEndpoint).Port;
                if (!Socket.OSSupportsIPv6)
                    return port;
                TcpListener ipv6 = new(IPAddress.IPv6Loopback, port);
                try
                {
                    ipv6.Start();
                    ipv6.Stop();
                    return port;
                }
                catch (SocketException exception) when (exception.SocketErrorCode == SocketError.AddressAlreadyInUse)
                {
                    // Busy on ::1, which a probe on 127.0.0.1 alone would have missed: the next one.
                }
                catch (SocketException)
                {
                    return port; // no usable IPv6 loopback here: 127.0.0.1 is all localhost can mean
                }
            }
            finally
            {
                ipv4.Stop();
            }
        }
        throw new FrogPackageException("No free local port was found for the registry.");
    }

    private async Task AcceptLoop()
    {
        while (!_stopping.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            // Always started, even when stopping: HandleSafely is what answers and closes the request (its deadline follows _stopping).
            _ = Task.Run(() => HandleSafely(context), CancellationToken.None);
        }
    }

    private async Task HandleSafely(HttpListenerContext context)
    {
        int status = 500;
        // Past the request's deadline its connection is dropped: that fails a read or write still waiting on a slow
        // client, which nothing else would interrupt (the listener's streams ignore cancellation once started).
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        deadline.CancelAfter(_options.RequestTimeout);
        await using CancellationTokenRegistration abort = deadline.Token.Register(() => Abort(context.Response));
        try
        {
            status = await Handle(context, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception) when (deadline.IsCancellationRequested)
        {
            status = 408;
        }
        catch (FrogPackageException exception)
        {
            status = exception switch
            {
                FrogPublishConflictException => 409,
                FrogPublishForbiddenException => 403,
                _ => 400
            };
            await WriteError(context.Response, status,
                exception.Hint is null ? exception.Message : exception.Message + " " + exception.Hint).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            status = 500;
            try
            {
                await WriteError(context.Response, 500, "Internal registry error.").ConfigureAwait(false);
            }
            catch (Exception) when (exception is not OutOfMemoryException)
            {
                // The client has gone; nothing left to tell it.
            }
        }
        finally
        {
            RequestLogged?.Invoke(context.Request.HttpMethod, context.Request.Url?.PathAndQuery ?? "?", status);
            try
            {
                context.Response.Close();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // Already closed by the client.
            }
        }
    }

    private static void Abort(HttpListenerResponse response)
    {
        try
        {
            response.Abort();
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // Already closed.
        }
    }

    private async Task<int> Handle(HttpListenerContext context, CancellationToken cancellation)
    {
        HttpListenerRequest request = context.Request;
        HttpListenerResponse response = context.Response;

        // A request with a body never keeps its connection: closing it is the only way not to read (drain) whatever
        // the client still sends after the answer — an unauthenticated upload, an oversized one, a body on a GET.
        if (request.HasEntityBody)
            response.KeepAlive = false;

        if (request.RawUrl is { } raw && raw.Length > _options.MaxUrlLength)
            return await WriteError(response, 414, $"The request target is over {_options.MaxUrlLength} characters.").ConfigureAwait(false);

        string path = request.Url?.AbsolutePath.TrimEnd('/') ?? "";
        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (!segments.All(IsPlainSegment))
            return await WriteError(response, 400, "Invalid path.").ConfigureAwait(false);

        if (request.HasEntityBody && !(request.HttpMethod == "PUT" && segments is ["v1", "packages"]))
            return await WriteError(response, 413, "This route takes no request body.").ConfigureAwait(false);

        // A private registry answers no read without a token; a token limited to some packages sees only those, and
        // the others as missing (404), so it does not learn which private names exist.
        FrogRegistryTokens.Entry? reader = null;
        if (request.HttpMethod == "GET" && ReadsArePrivate)
        {
            reader = Identify(request.Headers["Authorization"]);
            if (reader is null)
            {
                response.Headers["WWW-Authenticate"] = "Bearer";
                return await WriteError(response, 401, "This registry needs a token to read: frog login <its address>.")
                    .ConfigureAwait(false);
            }
        }
        bool MayRead(string package) => reader is null || reader.MayRead(package);

        if (request.HttpMethod == "GET" && segments.Length == 0)
            return await WriteHome(response, MayRead, cancellation).ConfigureAwait(false);

        if (segments.Length < 2 || segments[0] != "v1")
            return await WriteError(response, 404, "Unknown route.").ConfigureAwait(false);

        if (request.HttpMethod == "GET" && segments is ["v1", "search"])
        {
            IReadOnlyList<FrogSearchHit> hits = await _storage.SearchAsync(request.QueryString["q"] ?? "", cancellation)
                .ConfigureAwait(false);
            return await WriteJson(response, 200, FrogJson.Serialize(hits.Where(hit => MayRead(hit.Name)).ToArray()))
                .ConfigureAwait(false);
        }

        if (request.HttpMethod == "GET" && segments is ["v1", "packages", var name])
        {
            FrogPackageIndex? index = MayRead(name) ? await _storage.GetIndexAsync(name, cancellation).ConfigureAwait(false) : null;
            return index is null
                ? await WriteError(response, 404, $"Package '{name}' does not exist in this registry.").ConfigureAwait(false)
                : await WriteJson(response, 200, FrogJson.Serialize(index)).ConfigureAwait(false);
        }

        if (request.HttpMethod == "GET" && segments is ["v1", "packages", var package, var file] &&
            file.EndsWith(".zip", StringComparison.Ordinal))
        {
            string version = file[..^4];
            if (!FletPackageMetadata.IsValidName(package) || !FletPackageMetadata.TryParseVersion(version, out _))
                return await WriteError(response, 400, "Invalid name or version.").ConfigureAwait(false);
            FrogPackageIndex? index = MayRead(package) ? await _storage.GetIndexAsync(package, cancellation).ConfigureAwait(false) : null;
            if (index?.Find(version) is null)
                return await WriteError(response, 404, $"{package} {version} does not exist in this registry.").ConfigureAwait(false);
            byte[] archive = await _storage.DownloadAsync(package, version, cancellation).ConfigureAwait(false);
            response.StatusCode = 200;
            response.ContentType = "application/zip";
            response.ContentLength64 = archive.LongLength;
            await response.OutputStream.WriteAsync(archive, cancellation).ConfigureAwait(false);
            return 200;
        }

        if (request.HttpMethod == "PUT" && segments is ["v1", "packages"])
        {
            string client = request.RemoteEndPoint?.Address.ToString() ?? "?";
            if (!_publishLimiter.TryAcquire(client, out TimeSpan wait))
            {
                int seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
                response.Headers["Retry-After"] = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return await WriteError(response, 429,
                    $"Too many publish attempts from {client}: at most {_publishLimiter.Limit} per " +
                    $"{FrogFormat.Age(_publishLimiter.Window)}. Try again in {FrogFormat.Age(TimeSpan.FromSeconds(seconds))}.")
                    .ConfigureAwait(false);
            }
            FrogRegistryTokens.Entry? identity = null;
            if (RequiresToken)
            {
                identity = Identify(request.Headers["Authorization"]);
                if (identity is null)
                    return await WriteError(response, 401, "Missing or invalid publish token.").ConfigureAwait(false);
                if (!identity.Scopes.HasFlag(FrogTokenScopes.Publish))
                    return await WriteError(response, 403, "This token may not publish (its scope is read).").ConfigureAwait(false);
            }
            if (request.ContentLength64 > _options.MaxPublishBytes)
                return await WriteError(response, 413, ArchiveTooLarge).ConfigureAwait(false);
            byte[]? body = await ReadBody(request, _options.MaxPublishBytes, cancellation).ConfigureAwait(false);
            if (body is null)
                return await WriteError(response, 413, ArchiveTooLarge).ConfigureAwait(false);
            if (identity?.Packages is not null)
            {
                FrogFolderRegistry.Describe(body, out string packageName);
                if (!identity.MayPublish(packageName))
                    return await WriteError(response, 403, $"This token may not publish '{packageName}'.").ConfigureAwait(false);
            }
            // The owner of a tokens.json token publishes as that owner; a shared token is anonymous.
            string? publisher = identity is { Owner.Length: > 0 } ? identity.Owner : null;
            // A signature is kept when it is valid (the folder registry checks it); a malformed header is refused.
            string? signatureHeader = request.Headers[FrogSignatures.Header];
            FrogSignature? signature = signatureHeader is null ? null : FrogSignatures.FromHeader(signatureHeader) ??
                throw new FrogPackageException($"The {FrogSignatures.Header} header is malformed.");
            // The commit and tag it was published from, likewise: kept when well formed, refused otherwise.
            string? sourceHeader = request.Headers[FrogSources.Header];
            FrogPublishedSource? source = sourceHeader is null ? null : FrogSources.FromHeader(sourceHeader) ??
                throw new FrogPackageException($"The {FrogSources.Header} header is malformed.");
            FrogPublishedVersion published = await _storage.PublishAsAsync(body, publisher, signature, cancellation, source).ConfigureAwait(false);
            return await WriteJson(response, 201, FrogJson.Serialize(published)).ConfigureAwait(false);
        }

        return await WriteError(response, 405, "Method not supported on this route.").ConfigureAwait(false);
    }

    /// <summary>
    /// The token a bearer header presents, checked against <c>tokens.json</c> and the shared tokens by SHA-256 in
    /// constant time (all of them, whichever matches), or null. A <c>tokens.json</c> token wins over a shared one.
    /// </summary>
    private FrogRegistryTokens.Entry? Identify(string? header)
    {
        const string prefix = "Bearer ";
        if (header is null || !header.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        string presented = header[prefix.Length..].Trim();
        if (presented.Length == 0)
            return null;
        FrogRegistryTokens.Entry? shared = _sharedToken?.Identify(presented);
        FrogRegistryTokens.Entry? sharedRead = _sharedReadToken?.Identify(presented);
        FrogRegistryTokens.Entry? owned = FileTokens().Identify(presented);
        return owned ?? shared ?? sharedRead;
    }

    private string ArchiveTooLarge => $"The archive is over the registry limit of {FrogFormat.Bytes(_options.MaxPublishBytes)}.";

    /// <summary>
    /// A path segment, decoded, that can only ever name something inside the registry: no separator, no control
    /// character, no drive (<c>:</c>; so nothing rooted either), not <c>.</c> or <c>..</c>. The routes then check
    /// names and versions themselves, and the folder registry checks every path it builds stays under its root.
    /// </summary>
    internal static bool IsPlainSegment(string segment) =>
        segment.Length is > 0 and <= 256 &&
        segment is not ("." or "..") &&
        !segment.Any(character => char.IsControl(character) || character is '/' or '\\' or ':');

    /// <summary>The body, or null as soon as it passes <paramref name="limit"/> (a chunked upload announces no length).</summary>
    private static async Task<byte[]?> ReadBody(HttpListenerRequest request, long limit, CancellationToken cancellation)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await request.InputStream.ReadAsync(chunk, cancellation).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > limit)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private async Task<int> WriteHome(HttpListenerResponse response, Func<string, bool> mayRead, CancellationToken cancellation)
    {
        IReadOnlyList<FrogSearchHit> all = (await _storage.SearchAsync("", cancellation).ConfigureAwait(false))
            .Where(hit => mayRead(hit.Name)).ToArray();
        StringBuilder page = new();
        page.Append(FrogArt.RegistryBannerPlain);
        page.Append('\n');
        page.Append($"Froglet registry · {FrogFormat.Count(all.Count, "package", "packages")}\n\n");
        foreach (FrogSearchHit hit in all)
            page.Append($"  {hit.Name,-24} {hit.Version,-12} {hit.Description}\n");
        page.Append("\nAPI: GET /v1/packages/{name} · GET /v1/packages/{name}/{version}.zip · GET /v1/search?q= · PUT /v1/packages\n");
        byte[] bytes = Encoding.UTF8.GetBytes(page.ToString());
        response.StatusCode = 200;
        response.ContentType = "text/plain; charset=utf-8";
        response.ContentLength64 = bytes.LongLength;
        await response.OutputStream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
        return 200;
    }

    private static async Task<int> WriteJson(HttpListenerResponse response, int status, byte[] json)
    {
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = json.LongLength;
        await response.OutputStream.WriteAsync(json).ConfigureAwait(false);
        return status;
    }

    private static Task<int> WriteError(HttpListenerResponse response, int status, string message) =>
        WriteJson(response, status, FrogJson.Serialize(new FrogRegistryError(message)));

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        // Close once, never Stop then Close: in .NET's managed HttpListener (macOS, Linux) Stop() already releases
        // the endpoint, and the Close() after it then binds the port again just to unregister its prefix — which
        // throws "Address already in use" whenever another socket took the port in between.
        _listener.Close();
        if (_loop is not null)
            await _loop.ConfigureAwait(false);
        _stopping.Dispose();
    }
}
