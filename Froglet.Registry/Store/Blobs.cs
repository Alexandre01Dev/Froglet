using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Registry.Store;

/// <summary>How long a CDN may keep a blob.</summary>
public enum BlobCache
{
    /// <summary>Never changes (an archive of a published version): a year, <c>immutable</c>.</summary>
    Immutable,
    /// <summary>Changes on publish and yank (an index): a minute.</summary>
    Short,
    /// <summary>Not for public caching (a backup).</summary>
    Private
}

/// <summary>
/// Where archives, docs, the static index and backups live: a folder (<see cref="FileBlobStore"/>) or any
/// S3-compatible object store (<see cref="S3BlobStore"/>: Cloudflare R2, AWS S3, Backblaze B2, MinIO). Keys are
/// '/'-separated and made of <c>[A-Za-z0-9._+-]</c> segments only (<see cref="BlobKeys.IsValid"/>).
/// </summary>
public interface IBlobStore
{
    string Display { get; }

    Task PutAsync(string key, byte[] content, string contentType, BlobCache cache, CancellationToken cancellation = default);

    /// <summary>The blob's bytes, or null when there is none.</summary>
    Task<byte[]?> GetAsync(string key, CancellationToken cancellation = default);

    Task DeleteAsync(string key, CancellationToken cancellation = default);

    /// <summary>Whether a blob exists, without reading it.</summary>
    Task<bool> ExistsAsync(string key, CancellationToken cancellation = default);

    /// <summary>Whether the store answers, for <c>/readyz</c>.</summary>
    Task<bool> PingAsync(CancellationToken cancellation = default);
}

/// <summary>The keys the registry writes, in one place so the static mirror matches protocol v1's routes.</summary>
public static partial class BlobKeys
{
    /// <summary>The package index, at the path frog asks the registry for: a CDN in front of the bucket serves it.</summary>
    public static string Index(string name) => $"v1/packages/{name}";

    public static string Archive(string name, string version) => $"v1/packages/{name}/{version}.zip";

    public static string Doc(string name, string version, string path) => $"docs/{name}/{version}/{path}";

    public static string Backup(DateTimeOffset at) => $"backups/registry-{at.UtcDateTime:yyyyMMdd-HHmmss}.db";

    [GeneratedRegex("^[A-Za-z0-9._+-]+(/[A-Za-z0-9._+-]+)*$")]
    private static partial Regex Shape();

    /// <summary>Whether <paramref name="key"/> is a key the registry could have written: no '..', no '.', no empty segment.</summary>
    public static bool IsValid(string? key) =>
        key is { Length: > 0 and <= 512 } && Shape().IsMatch(key) && key.Split('/').All(segment => segment is not ("." or ".."));

    public static void Check(string key)
    {
        if (!IsValid(key))
            throw new ArgumentException($"Invalid blob key '{key}'.", nameof(key));
    }

    public static string CacheControl(BlobCache cache) => cache switch
    {
        BlobCache.Immutable => "public, max-age=31536000, immutable",
        BlobCache.Short => "public, max-age=60, stale-while-revalidate=300",
        _ => "private, no-store"
    };
}

/// <summary>
/// Blobs in a folder. A key never becomes a path: each blob is stored under the SHA-256 of its key
/// (<c>ab/abcdef….blob</c>), so no key, however crafted, can reach outside the folder. The single-machine profile;
/// put the folder on redundant storage, or use <see cref="S3BlobStore"/>.
/// </summary>
public sealed class FileBlobStore(string root) : IBlobStore
{
    public string Root { get; } = Path.GetFullPath(root);

    public string Display => "file:" + Root;

    private string PathOf(string key)
    {
        BlobKeys.Check(key);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(Root, hash[..2], hash + ".blob");
    }

    public async Task PutAsync(string key, byte[] content, string contentType, BlobCache cache, CancellationToken cancellation = default)
    {
        string path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(temporary, content, cancellation).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken cancellation = default)
    {
        string path = PathOf(key);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellation).ConfigureAwait(false) : null;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken cancellation = default) => Task.FromResult(File.Exists(PathOf(key)));

    public Task DeleteAsync(string key, CancellationToken cancellation = default)
    {
        string path = PathOf(key);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<bool> PingAsync(CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(Root);
        return Task.FromResult(Directory.Exists(Root));
    }
}

/// <summary>How to reach an S3-compatible bucket. Credentials come from the environment, never the command line.</summary>
/// <param name="Endpoint">
/// <c>https://&lt;account&gt;.r2.cloudflarestorage.com</c> for R2, <c>https://s3.&lt;region&gt;.amazonaws.com</c>,
/// <c>http://127.0.0.1:9000</c> for a local MinIO.
/// </param>
/// <param name="Bucket">The bucket the blobs are kept in.</param>
/// <param name="Region"><c>auto</c> for R2.</param>
/// <param name="AccessKeyId">The access key's id, read from the environment.</param>
/// <param name="SecretAccessKey">The access key's secret, read from the environment.</param>
public sealed record S3Options(Uri Endpoint, string Bucket, string Region, string AccessKeyId, string SecretAccessKey)
{
    /// <summary>
    /// Reads <c>s3://bucket?endpoint=https://…&amp;region=auto</c> and the keys from <c>FROGPKG_S3_ACCESS_KEY_ID</c> and
    /// <c>FROGPKG_S3_SECRET_ACCESS_KEY</c>.
    /// </summary>
    public static S3Options Parse(string location, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        Uri uri = new(location);
        Dictionary<string, string> query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]), StringComparer.Ordinal);
        if (!query.TryGetValue("endpoint", out string? endpoint))
            throw new ArgumentException("An s3:// location needs ?endpoint=https://… (for R2: https://<account>.r2.cloudflarestorage.com).");
        Uri endpointUri = new(endpoint);
        bool privateNetwork = query.GetValueOrDefault("allowHttp") == "true";
        if (endpointUri.Scheme != "https" && !IPAddress.TryParse(endpointUri.Host, out _) && endpointUri.Host != "localhost" && !privateNetwork)
            throw new ArgumentException("An S3 endpoint must be https, except on an IP address, localhost, or with &allowHttp=true on a private network.");
        string accessKey = environment("FROGPKG_S3_ACCESS_KEY_ID") ??
            throw new ArgumentException("Set FROGPKG_S3_ACCESS_KEY_ID and FROGPKG_S3_SECRET_ACCESS_KEY for an s3:// store.");
        string secret = environment("FROGPKG_S3_SECRET_ACCESS_KEY") ??
            throw new ArgumentException("Set FROGPKG_S3_SECRET_ACCESS_KEY for an s3:// store.");
        return new S3Options(endpointUri, uri.Host, query.GetValueOrDefault("region") ?? "auto", accessKey, secret);
    }
}

/// <summary>
/// Blobs in an S3-compatible bucket, addressed path-style, every request signed with AWS Signature Version 4
/// (<see cref="SigV4"/>). Works with Cloudflare R2 (free egress: the cheap way to serve archives through a CDN),
/// AWS S3, Backblaze B2 and MinIO.
/// </summary>
public sealed class S3BlobStore(S3Options options, HttpMessageHandler? handler = null) : IBlobStore, IDisposable
{
    private readonly HttpClient _http = handler is null ? new HttpClient() : new HttpClient(handler);

    public string Display => $"s3://{options.Bucket} at {options.Endpoint.Host}";

    internal Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    private Uri UriOf(string key)
    {
        BlobKeys.Check(key);
        string path = "/" + Uri.EscapeDataString(options.Bucket) + "/" + string.Join('/', key.Split('/').Select(SigV4.EncodeSegment));
        return new Uri(options.Endpoint, path);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, byte[] payload, IReadOnlyDictionary<string, string>? extra,
        CancellationToken cancellation)
    {
        using HttpRequestMessage request = new(method, uri);
        string payloadHash = SigV4.Hex(SHA256.HashData(payload));
        DateTime now = Clock();
        string amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        SortedDictionary<string, string> signed = new(StringComparer.Ordinal)
        {
            ["host"] = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}",
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = amzDate,
        };
        string authorization = SigV4.Authorization(method.Method, uri.AbsolutePath, uri.Query.TrimStart('?'), signed, payloadHash,
            options.Region, "s3", options.AccessKeyId, options.SecretAccessKey, now);
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        if (method == HttpMethod.Put)
        {
            request.Content = new ByteArrayContent(payload);
            foreach ((string name, string value) in extra ?? new Dictionary<string, string>())
            {
                // Content-Type belongs to the content, Cache-Control to the request; either refusing it would drop it.
                if (!request.Content.Headers.TryAddWithoutValidation(name, value) && !request.Headers.TryAddWithoutValidation(name, value))
                    throw new InvalidOperationException($"The header {name} cannot be sent.");
            }
        }
        return await _http.SendAsync(request, cancellation).ConfigureAwait(false);
    }

    public async Task PutAsync(string key, byte[] content, string contentType, BlobCache cache, CancellationToken cancellation = default)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Put, UriOf(key), content, new Dictionary<string, string>
        {
            ["Content-Type"] = contentType,
            ["Cache-Control"] = BlobKeys.CacheControl(cache),
        }, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new IOException($"The object store refused to store '{key}': HTTP {(int)response.StatusCode}.");
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken cancellation = default)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, UriOf(key), [], null, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new IOException($"The object store refused to read '{key}': HTTP {(int)response.StatusCode}.");
        return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken cancellation = default)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Head, UriOf(key), [], null, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;
        if (!response.IsSuccessStatusCode)
            throw new IOException($"The object store refused to look up '{key}': HTTP {(int)response.StatusCode}.");
        return true;
    }

    public async Task DeleteAsync(string key, CancellationToken cancellation = default)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, UriOf(key), [], null, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
            throw new IOException($"The object store refused to delete '{key}': HTTP {(int)response.StatusCode}.");
    }

    public async Task<bool> PingAsync(CancellationToken cancellation = default)
    {
        try
        {
            Uri bucket = new(options.Endpoint, "/" + Uri.EscapeDataString(options.Bucket) + "/");
            using HttpResponseMessage response = await SendAsync(HttpMethod.Head, bucket, [], null, cancellation).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// AWS Signature Version 4 for headers (docs.aws.amazon.com, "Create a signed AWS API request"): the canonical request,
/// the string to sign, the derived key and the signature. HMAC-SHA256 and SHA-256 come from .NET; this is only the
/// framing, checked against AWS's published test vector (get-vanilla) in the tests.
/// </summary>
public static class SigV4
{
    public static string Authorization(string method, string canonicalPath, string canonicalQuery,
        SortedDictionary<string, string> signedHeaders, string payloadHash, string region, string service,
        string accessKeyId, string secretAccessKey, DateTime utcNow)
    {
        string amzDate = utcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string date = utcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string headerNames = string.Join(';', signedHeaders.Keys);
        string canonicalHeaders = string.Concat(signedHeaders.Select(pair => pair.Key + ":" + pair.Value.Trim() + "\n"));
        string canonicalRequest = string.Join('\n', method, canonicalPath, canonicalQuery, canonicalHeaders, headerNames, payloadHash);
        string scope = $"{date}/{region}/{service}/aws4_request";
        string stringToSign = string.Join('\n', "AWS4-HMAC-SHA256", amzDate, scope,
            Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));
        byte[] key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secretAccessKey), date);
        key = Hmac(key, region);
        key = Hmac(key, service);
        key = Hmac(key, "aws4_request");
        string signature = Hex(Hmac(key, stringToSign));
        return $"AWS4-HMAC-SHA256 Credential={accessKeyId}/{scope}, SignedHeaders={headerNames}, Signature={signature}";
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    public static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    /// <summary>A path segment encoded as SigV4 wants: everything but the unreserved characters percent-encoded.</summary>
    public static string EncodeSegment(string segment)
    {
        StringBuilder builder = new(segment.Length);
        foreach (byte value in Encoding.UTF8.GetBytes(segment))
        {
            char character = (char)value;
            if (char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '~')
                builder.Append(character);
            else
                builder.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }
}
