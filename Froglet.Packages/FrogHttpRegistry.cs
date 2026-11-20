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
/// Errors carry <c>{"error": "…"}</c> with a French message meant for the user.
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
        return FrogJson.ReadIndex(body);
    }

    public async Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await Send(HttpMethod.Get, $"v1/packages/{name}/{version}.zip", null, null,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new FrogPackageException($"L'archive de {name} {version} est introuvable sur {Location}.");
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
            throw new FrogPackageException($"Le registre {Location} est injoignable : {exception.Message}", exception,
                "Vérifiez l'adresse du registre ou lancez-en un en local : frog registry serve");
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FrogPackageException($"Le registre {Location} ne répond pas.", exception);
        }
    }

    private async Task<byte[]> Read(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return body;
        string message = FrogJson.ReadError(body) ?? $"réponse HTTP {(int)response.StatusCode}";
        string? hint = response.StatusCode == HttpStatusCode.Unauthorized
            ? "Passez le jeton du registre avec --token ou la variable FROG_TOKEN."
            : null;
        throw new FrogPackageException($"{Location} : {message}", hint);
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>The version of the frog tooling, shown by the CLI and sent as the HTTP user agent.</summary>
public static class FrogVersion
{
    public const string Text = "0.1.0";
}
