using System.Net;
using System.Net.Http.Headers;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// The HTTP registry protocol, version 1. Every route is relative to the registry base URL:
/// <list type="table">
/// <item><term><c>GET  v1/packages/{name}</c></term><description>the package index (JSON), 404 if unknown</description></item>
/// <item><term><c>GET  v1/packages/{name}/{version}.zip</c></term><description>the archive bytes</description></item>
/// <item><term><c>GET  v1/search?q={text}</c></term><description>search hits (JSON array)</description></item>
/// <item><term><c>PUT  v1/packages</c></term><description>publish; body = archive, <c>Authorization: Bearer</c> when the server has a token</description></item>
/// </list>
/// Errors carry <c>{"error": "…"}</c> with a message meant for the user.
/// </summary>
public sealed class FrogHttpRegistry : IFrogRegistry, IDisposable
{
    private const int MaxRedirects = 5;
    private static readonly HashSet<string> WarnedOrigins = new(StringComparer.Ordinal);

    private readonly HttpClient _client;
    private readonly Uri _base;
    private readonly string? _token;
    private readonly Action<string>? _warn;
    private readonly Func<string, IPAddress[]>? _resolve;

    /// <param name="baseUri">The registry's address.</param>
    /// <param name="handler">The HTTP handler (tests); by default one that follows no redirect by itself.</param>
    /// <param name="token">
    /// The token presented on every request, reads included, for a registry that requires one: see
    /// <see cref="FrogTokenSource"/> for which registry gets which token. Never sent over plain HTTP outside the local
    /// network, nor along a redirect to another origin.
    /// </param>
    /// <param name="warn">Receives the warning about a token sent over plain HTTP on a local network (once per run).</param>
    /// <param name="resolve">The host-name resolver that decides whether plain HTTP keeps to a local network (tests).</param>
    public FrogHttpRegistry(Uri baseUri, HttpMessageHandler? handler = null, string? token = null, Action<string>? warn = null,
        Func<string, IPAddress[]>? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        _base = baseUri.AbsoluteUri.EndsWith('/') ? baseUri : new Uri(baseUri.AbsoluteUri + "/");
        _token = string.IsNullOrEmpty(token) ? null : token;
        _warn = warn;
        _resolve = resolve;
        // Redirects are followed by Send, which decides what may travel along with them.
        _client = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false });
        _client.Timeout = TimeSpan.FromSeconds(100);
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("frog", FrogVersion.Text));
    }

    public string Location => _base.AbsoluteUri.TrimEnd('/');

    public async Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
    {
        if (!FletPackageMetadata.IsValidName(name))
            return null;
        using HttpResponseMessage response = await Send(HttpMethod.Get, $"v1/packages/{name}", null, null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        byte[] body = await Read(response, cancellationToken, reading: true);
        try
        {
            return FrogJson.ReadIndex(body);
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new FrogPackageException($"{Location} sent an unreadable index for '{name}'.", exception);
        }
    }

    public async Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get, $"v1/packages/{name}/{version}.zip", null, null,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new FrogPackageException($"The archive of {name} {version} is not on {Location}.");
        return await Read(response, cancellationToken, reading: true);
    }

    public async Task<IReadOnlyList<FrogSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get,
            "v1/search?q=" + Uri.EscapeDataString(query), null, null, cancellationToken);
        return FrogJson.ReadHits(await Read(response, cancellationToken, reading: true));
    }

    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default) =>
        PublishAsync(archive, token, null, cancellationToken);

    /// <summary>
    /// Publishes, with the signature in the <see cref="FrogSignatures.Header"/> header. A registry that predates
    /// signatures ignores the header; frogpkg checks it and keeps it in the index (protocol v1, unchanged otherwise).
    /// </summary>
    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature,
        CancellationToken cancellationToken = default) =>
        PublishAsync(archive, token, signature, null, cancellationToken);

    /// <summary>
    /// Publishes with the signature, if any, and the source it was made from in the <see cref="FrogSources.Header"/>
    /// header (ignored by a registry that predates it).
    /// </summary>
    public async Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature,
        FrogPublishedSource? source, CancellationToken cancellationToken = default)
    {
        ByteArrayContent content = new(archive);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        using HttpResponseMessage response = await Send(HttpMethod.Put, "v1/packages", content, token, cancellationToken,
            signature is null ? null : FrogSignatures.ToHeader(signature), source is null ? null : FrogSources.ToHeader(source));
        FrogPublishedVersion published = FrogJson.ReadVersion(await Read(response, cancellationToken));
        if (signature is not null && published.Signature is null)
        {
            throw new FrogPackageException($"{Location} published {published.Version} but did not keep its signature.",
                "This registry predates signatures: the version is published unsigned.");
        }
        return published;
    }

    /// <summary>Yanks (or, with <paramref name="undo"/>, restores) a version: protocol v2, needs a token with the yank scope.</summary>
    public async Task YankAsync(string name, string version, bool undo, string? token, CancellationToken cancellationToken = default)
    {
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _))
            throw new FrogPackageException($"Invalid package '{name}@{version}'.");
        using HttpResponseMessage response = await Send(HttpMethod.Post,
            $"api/v2/packages/{name}/{Uri.EscapeDataString(version)}/{(undo ? "unyank" : "yank")}",
            new ByteArrayContent([]), token, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound && response.Content.Headers.ContentType?.MediaType != "application/json")
            throw new FrogPackageException($"{Location} does not support yanking (protocol v2).");
        await Read(response, cancellationToken);
    }

    /// <summary>Registers a signing public key for the token's publisher: protocol v2, needs the keys scope.</summary>
    public async Task RegisterKeyAsync(string publicKeyBase64, string? label, string? token, CancellationToken cancellationToken = default)
    {
        string body = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["publicKey"] = publicKeyBase64,
            ["label"] = label
        }, FrogJsonContext.Default.DictionaryStringString);
        StringContent content = new(body, System.Text.Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Send(HttpMethod.Post, "api/v2/me/keys", content, token, cancellationToken);
        await Read(response, cancellationToken);
    }

    /// <summary>What to do when the registry is out of reach; a registry on a local network is so off that network.</summary>
    private string UnreachableHint() =>
        FrogToolchain.IsLocalNetworkHost(_base)
            ? $"{_base.Host} is on a local network: connect to that network, or use another registry for this command " +
              "(--registry <url|folder>). frog doctor shows which registry is configured."
            : "Check the registry address, or run one locally: frog registry serve";

    private async Task<HttpResponseMessage> Send(
        HttpMethod method, string relative, HttpContent? content, string? token, CancellationToken cancellationToken,
        string? signatureHeader = null, string? sourceHeader = null)
    {
        token ??= _token;
        Uri target = new(_base, relative);
        for (int redirects = 0; ; redirects++)
        {
            // The token goes only where it was meant to: under the registry's own address (its origin and its path, so
            // https://h/teamA's token never follows a redirect to https://h/teamB), over a transport that keeps it.
            string? presented = token is not null && UnderBase(target) ? token : null;
            if (presented is not null)
                CheckTransport(target);
            HttpResponseMessage response;
            using (HttpRequestMessage request = new(method, target) { Content = content })
            {
                if (presented is not null)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", presented);
                if (signatureHeader is not null)
                    request.Headers.TryAddWithoutValidation(FrogSignatures.Header, signatureHeader);
                if (sourceHeader is not null)
                    request.Headers.TryAddWithoutValidation(FrogSources.Header, sourceHeader);
                try
                {
                    response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException exception)
                {
                    throw new FrogPackageException($"The registry {Location} is unreachable: {exception.Message}", exception,
                        UnreachableHint());
                }
                catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new FrogPackageException($"The registry {Location} does not answer.", exception, UnreachableHint());
                }
            }
            // Only reads follow a redirect: a publish's body is not sent twice.
            if (!IsRedirect(response.StatusCode) || (method != HttpMethod.Get && method != HttpMethod.Head))
                return response;
            Uri? next = response.Headers.Location is { } location ? new Uri(target, location) : null;
            response.Dispose();
            if (next is null || redirects >= MaxRedirects)
                throw new FrogPackageException($"{Location} redirects without end, or without saying where.");
            if (next.Scheme != Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttp)
                throw new FrogPackageException($"{Location} redirected to an address frog does not fetch ({next.Scheme}:).");
            if (target.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps)
            {
                throw new FrogPackageException(
                    $"{Location} redirected an HTTPS request to plain HTTP ({FrogRegistryAddress.Redact(next.GetLeftPart(UriPartial.Path))}): " +
                    "frog does not follow it.");
            }
            target = next;
        }
    }

    /// <summary>Whether <paramref name="target"/> is the registry's origin and lies under its path.</summary>
    private bool UnderBase(Uri target) =>
        FrogRegistryAddress.Origin(target) == FrogRegistryAddress.Origin(_base) &&
        target.AbsolutePath.StartsWith(_base.AbsolutePath, StringComparison.Ordinal);

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or
            HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>Refuses a token over plain HTTP to the internet; warns, once per run and origin, on a local network.</summary>
    private void CheckTransport(Uri target)
    {
        switch (FrogRegistryAddress.TransportFor(target, _resolve))
        {
            case FrogTokenTransport.Refused:
                throw new FrogPackageException(
                    $"frog does not send the token of {Location} over plain HTTP: {target.Host} does not resolve to " +
                    "loopback or local-network addresses only, so anyone on the way could read it.",
                    $"Use the registry's https:// address. If it really is on a network you trust, list it in " +
                    $"{FrogRegistryAddress.AllowHttpTokenVariable}.");
            case FrogTokenTransport.LocalNetwork:
                bool first;
                lock (WarnedOrigins)
                    first = WarnedOrigins.Add(FrogRegistryAddress.Origin(target));
                if (first)
                    _warn?.Invoke($"the token for {Location} travels over plain HTTP: anyone on that network can read it.");
                break;
        }
    }

    private async Task<byte[]> Read(HttpResponseMessage response, CancellationToken cancellationToken, bool reading = false)
    {
        byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return body;
        string message = FrogJson.ReadError(body) ?? $"HTTP status {(int)response.StatusCode}";
        if (reading && response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw _token is null
                ? new FrogPackageException($"{Location} needs a token to read its packages: {message}",
                    $"Store your token for it once: frog login {Location}")
                : new FrogPackageException($"{Location} refused the token frog sent (expired, revoked or mistyped): {message}",
                    $"Replace it: frog login {Location}");
        }
        if (reading && response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new FrogPackageException($"{Location}: this token may not read here: {message}",
                "Ask the registry's administrator for a token with the 'read' scope (or 'publish') that covers the package.");
        }
        string? hint = response.StatusCode == HttpStatusCode.Unauthorized
            ? $"Name the registry and give its token (--registry {Location} with --token or FROG_TOKEN), or store it once: " +
              $"frog login {Location}"
            : null;
        // The refusals keep their meaning across the wire, so frog explains them as the folder registry would.
        throw response.StatusCode switch
        {
            HttpStatusCode.Forbidden => new FrogPublishForbiddenException($"{Location}: {message}", hint),
            HttpStatusCode.Conflict => new FrogPublishConflictException($"{Location}: {message}", hint),
            _ => new FrogPackageException($"{Location}: {message}", hint)
        };
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>The version of the frog tooling, shown by the CLI and sent as the HTTP user agent.</summary>
public static class FrogVersion
{
    public const string Text = "0.1.2";
}
