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
    private readonly HttpClient _client;
    private readonly Uri _base;

    public FrogHttpRegistry(Uri baseUri, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        _base = baseUri.AbsoluteUri.EndsWith('/') ? baseUri : new Uri(baseUri.AbsoluteUri + "/");
        _client = handler is null ? new HttpClient() : new HttpClient(handler);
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
        byte[] body = await Read(response, cancellationToken);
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
        return await Read(response, cancellationToken);
    }

    public async Task<IReadOnlyList<FrogSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get,
            "v1/search?q=" + Uri.EscapeDataString(query), null, null, cancellationToken);
        return FrogJson.ReadHits(await Read(response, cancellationToken));
    }

    public async Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default)
    {
        ByteArrayContent content = new(archive);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        using HttpResponseMessage response = await Send(HttpMethod.Put, "v1/packages", content, token, cancellationToken);
        return FrogJson.ReadVersion(await Read(response, cancellationToken));
    }

    private async Task<HttpResponseMessage> Send(
        HttpMethod method, string relative, HttpContent? content, string? token, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(method, new Uri(_base, relative)) { Content = content };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            return await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new FrogPackageException($"The registry {Location} is unreachable: {exception.Message}", exception,
                "Check the registry address, or run one locally: frog registry serve");
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FrogPackageException($"The registry {Location} does not answer.", exception);
        }
    }

    private async Task<byte[]> Read(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return body;
        string message = FrogJson.ReadError(body) ?? $"HTTP status {(int)response.StatusCode}";
        string? hint = response.StatusCode == HttpStatusCode.Unauthorized
            ? "Pass the registry token with --token or the FROG_TOKEN variable."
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
    public const string Text = "0.1.0";
}
