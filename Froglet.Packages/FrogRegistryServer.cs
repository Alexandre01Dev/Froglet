using System.Net;
using System.Security.Cryptography;
using System.Text;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// A self-hostable registry: serves a <see cref="FrogFolderRegistry"/> over the protocol documented
/// on <see cref="FrogHttpRegistry"/>. It has no dependency beyond the base library — start it with
/// <c>frog registry serve</c>, put it behind any reverse proxy for TLS, back up its folder.
/// </summary>
public sealed class FrogRegistryServer : IAsyncDisposable
{
    private readonly FrogFolderRegistry _storage;
    private readonly string? _token;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stopping = new();
    private Task? _loop;

    public FrogRegistryServer(FrogFolderRegistry storage, string? token = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _token = string.IsNullOrEmpty(token) ? null : token;
    }

    /// <summary>The base URL clients use, once started.</summary>
    public Uri? Address { get; private set; }

    /// <summary>Called for every handled request: method, path, status. For the CLI's access log.</summary>
    public Action<string, string, int>? RequestLogged { get; set; }

    /// <summary>Starts listening on <paramref name="host"/>:<paramref name="port"/>; port 0 picks a free one.</summary>
    public void Start(string host = "localhost", int port = 0)
    {
        if (port == 0)
            port = FreePort();
        string prefixHost = host is "0.0.0.0" or "*" ? "+" : host;
        _listener.Prefixes.Add($"http://{prefixHost}:{port}/");
        _listener.Start();
        Address = new Uri($"http://{(prefixHost == "+" ? "localhost" : host)}:{port}/");
        _loop = Task.Run(AcceptLoop);
    }

    private static int FreePort()
    {
        System.Net.Sockets.TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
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
            _ = Task.Run(() => HandleSafely(context));
        }
    }

    private async Task HandleSafely(HttpListenerContext context)
    {
        int status = 500;
        try
        {
            status = await Handle(context).ConfigureAwait(false);
        }
        catch (FrogPackageException exception)
        {
            status = exception is FrogPublishConflictException ? 409 : 400;
            await WriteError(context.Response, status, exception.Message).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            status = 500;
            try
            {
                await WriteError(context.Response, 500, "Erreur interne du registre.").ConfigureAwait(false);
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

    private async Task<int> Handle(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;
        HttpListenerResponse response = context.Response;
        string path = request.Url?.AbsolutePath.TrimEnd('/') ?? "";
        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        CancellationToken cancellation = _stopping.Token;

        if (request.HttpMethod == "GET" && segments.Length == 0)
            return await WriteHome(response).ConfigureAwait(false);

        if (segments.Length < 2 || segments[0] != "v1")
            return await WriteError(response, 404, "Route inconnue.").ConfigureAwait(false);

        if (request.HttpMethod == "GET" && segments is ["v1", "search"])
        {
            IReadOnlyList<FrogSearchHit> hits = await _storage.SearchAsync(request.QueryString["q"] ?? "", cancellation)
                .ConfigureAwait(false);
            return await WriteJson(response, 200, FrogJson.Serialize(hits.ToArray())).ConfigureAwait(false);
        }

        if (request.HttpMethod == "GET" && segments is ["v1", "packages", var name])
        {
            FrogPackageIndex? index = await _storage.GetIndexAsync(name, cancellation).ConfigureAwait(false);
            return index is null
                ? await WriteError(response, 404, $"Le paquet « {name} » n'existe pas dans ce registre.").ConfigureAwait(false)
                : await WriteJson(response, 200, FrogJson.Serialize(index)).ConfigureAwait(false);
        }

        if (request.HttpMethod == "GET" && segments is ["v1", "packages", var package, var file] &&
            file.EndsWith(".zip", StringComparison.Ordinal))
        {
            string version = file[..^4];
            if (!FletPackageMetadata.IsValidName(package) || !FletPackageMetadata.TryParseVersion(version, out _))
                return await WriteError(response, 400, "Nom ou version invalide.").ConfigureAwait(false);
            FrogPackageIndex? index = await _storage.GetIndexAsync(package, cancellation).ConfigureAwait(false);
            if (index?.Find(version) is null)
                return await WriteError(response, 404, $"{package} {version} n'existe pas dans ce registre.").ConfigureAwait(false);
            byte[] archive = await _storage.DownloadAsync(package, version, cancellation).ConfigureAwait(false);
            response.StatusCode = 200;
            response.ContentType = "application/zip";
            response.ContentLength64 = archive.LongLength;
            await response.OutputStream.WriteAsync(archive, cancellation).ConfigureAwait(false);
            return 200;
        }

        if (request.HttpMethod == "PUT" && segments is ["v1", "packages"])
        {
            if (_token is not null && !Authorized(request.Headers["Authorization"]))
                return await WriteError(response, 401, "Jeton de publication absent ou invalide.").ConfigureAwait(false);
            if (request.ContentLength64 > FrogArchive.MaxArchiveBytes)
                return await WriteError(response, 413, "Archive trop grosse.").ConfigureAwait(false);
            byte[] body = await ReadBody(request, cancellation).ConfigureAwait(false);
            FrogPublishedVersion published = await _storage.PublishAsync(body, null, cancellation).ConfigureAwait(false);
            return await WriteJson(response, 201, FrogJson.Serialize(published)).ConfigureAwait(false);
        }

        return await WriteError(response, 405, "Méthode non prise en charge sur cette route.").ConfigureAwait(false);
    }

    private bool Authorized(string? header)
    {
        const string prefix = "Bearer ";
        if (header is null || !header.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        byte[] given = Encoding.UTF8.GetBytes(header[prefix.Length..].Trim());
        byte[] expected = Encoding.UTF8.GetBytes(_token!);
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    private static async Task<byte[]> ReadBody(HttpListenerRequest request, CancellationToken cancellation)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await request.InputStream.ReadAsync(chunk, cancellation).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > FrogArchive.MaxArchiveBytes)
                throw new FrogPackageException("Archive trop grosse.");
        }
        return buffer.ToArray();
    }

    private async Task<int> WriteHome(HttpListenerResponse response)
    {
        IReadOnlyList<FrogSearchHit> all = await _storage.SearchAsync("", _stopping.Token).ConfigureAwait(false);
        StringBuilder page = new();
        page.Append(FrogArt.RegistryBannerPlain);
        page.Append('\n');
        page.Append($"Registre Froglet · {FrogFormat.Count(all.Count, "paquet", "paquets")}\n\n");
        foreach (FrogSearchHit hit in all)
            page.Append($"  {hit.Name,-24} {hit.Version,-12} {hit.Description}\n");
        page.Append("\nAPI : GET /v1/packages/{nom} · GET /v1/packages/{nom}/{version}.zip · GET /v1/search?q= · PUT /v1/packages\n");
        byte[] bytes = Encoding.UTF8.GetBytes(page.ToString());
        response.StatusCode = 200;
        response.ContentType = "text/plain; charset=utf-8";
        response.ContentLength64 = bytes.LongLength;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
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
        if (_listener.IsListening)
            _listener.Stop();
        _listener.Close();
        if (_loop is not null)
            await _loop.ConfigureAwait(false);
        _stopping.Dispose();
    }
}
