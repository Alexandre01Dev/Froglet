using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>A downloaded native file, verified and in the cache.</summary>
/// <param name="CachePath">The verified file in the download cache.</param>
/// <param name="Downloaded">False when the cache already held it (nothing was requested).</param>
/// <param name="Bytes">Its size.</param>
/// <param name="Notices">What a person should know about the download: a redirect to another host.</param>
public sealed record FrogFetchedNativeFile(string CachePath, bool Downloaded, long Bytes, IReadOnlyList<string> Notices);

/// <summary>
/// Downloads the prebuilt native files packages point to (<c>native fnv osx-arm64 https://… sha256:…</c>) into a
/// content-addressed cache shared by every project (<c>~/.frog/cache/native-files/&lt;sha256&gt;</c>).
/// <list type="bullet">
/// <item>HTTPS only — plain HTTP to a loopback host is accepted for local mirrors and tests, never another host;</item>
/// <item>the body streams into a temporary file while it is hashed, and only a file whose SHA-256 is the declared
/// one ever gets its cache name: a mismatch deletes it, so nothing else can read an unverified byte;</item>
/// <item>redirects are followed by hand, at most <see cref="MaxRedirects"/>, each hop held to the same URL rules;
/// one to another host is followed and reported, one from HTTPS to HTTP refused;</item>
/// <item>a size limit is checked against <c>Content-Length</c> before reading and against the bytes received;</item>
/// <item>a cache hit is re-hashed, and a damaged entry downloaded again.</item>
/// </list>
/// </summary>
public sealed class FrogNativeFetcher : IDisposable
{
    public const int MaxRedirects = 5;

    /// <summary>The default size limit for one downloaded native file: 256 MiB.</summary>
    public const long DefaultMaxBytes = 256L * 1024 * 1024;

    private readonly HttpClient _client;
    private readonly long _maxBytes;

    /// <param name="cacheDirectory">The download cache (<c>~/.frog/cache/native-files</c>).</param>
    /// <param name="maxBytes">The largest file accepted.</param>
    /// <param name="handler">The HTTP handler; tests pass one, others get a handler that never redirects on its own.</param>
    /// <param name="timeout">How long one download may take.</param>
    public FrogNativeFetcher(string cacheDirectory, long maxBytes = DefaultMaxBytes, HttpMessageHandler? handler = null,
        TimeSpan? timeout = null)
    {
        CacheDirectory = Path.GetFullPath(cacheDirectory);
        _maxBytes = maxBytes;
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = true,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(30)
        }, disposeHandler: handler is null)
        {
            Timeout = timeout ?? TimeSpan.FromMinutes(10)
        };
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("frog", FrogVersion.Text));
    }

    public string CacheDirectory { get; }

    /// <summary>Where a verified file with this hash lives in the cache.</summary>
    public string CachePathOf(string sha256) => Path.Combine(CacheDirectory, sha256);

    /// <summary>The cached file when it is there and still matches its hash (a damaged entry is deleted).</summary>
    public string? TryCached(string sha256)
    {
        string path = CachePathOf(sha256);
        if (!File.Exists(path))
            return null;
        if (HashFile(path) == sha256)
            return path;
        File.Delete(path);
        return null;
    }

    /// <summary>Takes <paramref name="download"/> from the cache, or downloads and verifies it.</summary>
    /// <param name="download">The declaration.</param>
    /// <param name="owner">The package, for messages.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    public async Task<FrogFetchedNativeFile> FetchAsync(FletNativeDownload download, string owner,
        CancellationToken cancellationToken = default)
    {
        if (TryCached(download.Sha256) is { } cached)
            return new FrogFetchedNativeFile(cached, false, new FileInfo(cached).Length, []);

        Directory.CreateDirectory(CacheDirectory);
        List<string> notices = [];
        Uri original = new(download.Url);
        Uri current = original;
        for (int hop = 0; ; hop++)
        {
            if (!FletNativeFiles.IsDownloadUrl(current))
            {
                throw new FrogPackageException(
                    $"The native library '{download.Name}' of {owner} would be downloaded from {Display(current)}, which is " +
                    "not https; frog downloads native files over https only.",
                    current.Scheme == Uri.UriSchemeHttp && hop > 0
                        ? "The server redirected an https download to plain http. Ask the package's author to fix the URL."
                        : null);
            }

            using HttpRequestMessage request = new(HttpMethod.Get, current);
            HttpResponseMessage response;
            try
            {
                response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException exception)
            {
                throw new FrogPackageException(
                    $"Cannot download the native library '{download.Name}' of {owner} from {Display(current)}: {exception.Message}");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new FrogPackageException(
                    $"The download of the native library '{download.Name}' of {owner} from {Display(current)} timed out.");
            }

            using (response)
            {
                if (IsRedirect(response.StatusCode))
                {
                    Uri? target = response.Headers.Location;
                    if (target is null)
                        throw new FrogPackageException($"{Display(current)} answered a redirect without a Location header.");
                    if (hop + 1 > MaxRedirects)
                    {
                        throw new FrogPackageException(
                            $"The download of '{download.Name}' of {owner} was redirected more than {MaxRedirects} times; " +
                            $"stopped at {Display(current)}.");
                    }
                    Uri next = target.IsAbsoluteUri ? target : new Uri(current, target);
                    if (current.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps)
                    {
                        throw new FrogPackageException(
                            $"The download of '{download.Name}' of {owner} from {Display(current)} was redirected to " +
                            $"{Display(next)}: frog downloads native files over https only, and never follows https to plain http.",
                            "Ask the package's author to fix the URL.");
                    }
                    if (!string.Equals(next.Host, current.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        notices.Add($"{owner}: the download of '{download.Name}' from {current.Host} was redirected to " +
                                    $"another host, {next.Host}; the file is still checked against its SHA-256.");
                    }
                    current = next;
                    continue;
                }

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new FrogPackageException(
                        $"Cannot download the native library '{download.Name}' of {owner}: {Display(current)} answered " +
                        $"{(int)response.StatusCode} {response.ReasonPhrase}.");
                }
                if (response.Content.Headers.ContentLength is { } length && length > _maxBytes)
                    throw TooLarge(download, owner, length);

                long bytes = await StoreVerifiedAsync(response, download, owner, cancellationToken).ConfigureAwait(false);
                return new FrogFetchedNativeFile(CachePathOf(download.Sha256), true, bytes, notices);
            }
        }
    }

    /// <summary>Streams the body into a temporary file while hashing it; renames it into the cache only if it matches.</summary>
    private async Task<long> StoreVerifiedAsync(HttpResponseMessage response, FletNativeDownload download, string owner,
        CancellationToken cancellationToken)
    {
        string temporary = Path.Combine(CacheDirectory, "." + download.Sha256 + "." + Guid.NewGuid().ToString("N") + ".partial");
        long total = 0;
        try
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream file = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                             FileOptions.Asynchronous))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > _maxBytes)
                        throw TooLarge(download, owner, total);
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }

            string actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (actual != download.Sha256)
            {
                throw new FrogPackageException(
                    $"The native library '{download.Name}' of {owner} does not match its hash: {download.Url} served " +
                    $"sha256:{actual[..16]}…, the package declares sha256:{download.Sha256[..16]}…. Nothing was installed.",
                    "The file changed upstream or was tampered with. Ask the package's author to publish a version with " +
                    "the right hash; do not edit the hash yourself unless you trust the new file.");
            }

            File.Move(temporary, CachePathOf(download.Sha256), overwrite: true);
            return total;
        }
        catch (HttpRequestException exception)
        {
            throw new FrogPackageException(
                $"The download of the native library '{download.Name}' of {owner} broke off: {exception.Message}");
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private FrogPackageException TooLarge(FletNativeDownload download, string owner, long bytes) =>
        new($"The native library '{download.Name}' of {owner} is over the {FrogFormat.Bytes(_maxBytes)} limit " +
            $"for a downloaded file ({FrogFormat.Bytes(bytes)} so far); nothing was installed.");

    /// <summary>The lowercase hex SHA-256 of a file.</summary>
    public static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>A URL as shown to a person: without its query string, which may carry a signature.</summary>
    private static string Display(Uri uri) => uri.GetLeftPart(UriPartial.Path);

    public void Dispose() => _client.Dispose();
}
