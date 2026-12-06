using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Froglet.Registry.Web;

/// <summary>
/// The playground this registry serves for runnable examples, as pages refer to it: a build id that changes whenever
/// one of its files changes, so everything under <c>/run/b/{build}/</c> can be cached as immutable, and
/// the bytes a reader's first Run downloads (shown on the Run button). Computed once, when first asked.
/// </summary>
public sealed record RunHost(string Build, long Bytes)
{
    /// <summary>The folder pages load the playground from.</summary>
    public string Base => $"/run/b/{Build}/";

    /// <summary>
    /// What the first Run (or Edit: the same files, the editor is the code block itself) fetches besides the runtime's
    /// own files: the page's scripts, the code block's editor and its styles, the runtime frame and its scripts.
    /// </summary>
    private static readonly string[] FirstRunFiles =
    [
        "froglet-runnable.js", "froglet-embed.js", "froglet-code.js", "froglet-code.css", "runtime.html", "runtime-frame.js",
        "froglet-playground.js", "froglet-worker.js", "froglet-runtime.js",
    ];

    public static RunHost? Of(string? playground)
    {
        if (playground is null || !Directory.Exists(playground))
            return null;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Add(hash, "playground", playground);
        string build = Convert.ToHexString(hash.GetHashAndReset())[..16].ToLowerInvariant();

        long bytes = FirstRunFiles.Sum(name => Sent(Path.Combine(playground, name)));
        string framework = Path.Combine(playground, "_framework");
        if (Directory.Exists(framework))
        {
            bytes += Directory.EnumerateFiles(framework)
                .Where(file => Path.GetExtension(file) is ".wasm" or ".js" or ".dat" &&
                               !Path.GetFileName(file).StartsWith("Microsoft.DotNet.HotReload", StringComparison.Ordinal))
                .Sum(Sent);
        }
        return new RunHost(build, bytes);
    }

    /// <summary>"1.4 MB": the size on the Run button.</summary>
    public string Size => Bytes switch
    {
        < 1024 * 1024 => (Bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " kB",
        _ => (Bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
    };

    /// <summary>The bytes sent for a file: its Brotli copy when there is one (ServeStatic prefers it).</summary>
    private static long Sent(string file)
    {
        if (File.Exists(file + ".br"))
            return new FileInfo(file + ".br").Length;
        return File.Exists(file) ? new FileInfo(file).Length : 0;
    }

    private static void Add(IncrementalHash hash, string label, string folder)
    {
        string root = Path.GetFullPath(folder);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            FileInfo info = new(file);
            string line = $"{label}\n{Path.GetRelativePath(root, file).Replace('\\', '/')}\n{info.Length}\n{info.LastWriteTimeUtc.Ticks}\n";
            hash.AppendData(Encoding.UTF8.GetBytes(line));
        }
    }
}

/// <summary>
/// The origin runnable examples' frames are served from: never the registry's own. A frame needs a real origin (a
/// sandbox with an opaque origin can start no worker and gets no HTTP cache in Chrome), and a real origin other than
/// the registry's keeps it from the registry's cookies, storage and pages. Configured with <c>--run-origin</c>
/// (another host, ideally another site, like CodePen's cdpn.io); on a local registry with no public URL it is
/// <c>http://run.localhost:{port}</c>, which browsers resolve to the loopback. The run host serves only what the frames
/// need: <c>/run/</c>, the runnable API and the archives.
/// </summary>
public static partial class RunOrigins
{
    public const string LocalHost = "run.localhost";

    /// <summary>The frames' origin as this request reached the registry, or null when none is configured.</summary>
    public static string? For(HttpContext context, RegistryOptions options) =>
        options.RunOrigin is { } origin ? Origin(origin)
        : options.PublicUrl is null ? $"http://{LocalHost}:{Port(context)}" // NOSONAR: loopback origin of a registry run without a public URL (local development); no TLS there
        : null;

    /// <summary>Whether this request came to the run host.</summary>
    public static bool IsRunHost(HttpContext context, RegistryOptions options) =>
        options.RunOrigin is { } origin
            ? string.Equals(context.Request.Host.Value, origin.Authority, StringComparison.OrdinalIgnoreCase)
            : options.PublicUrl is null && string.Equals(context.Request.Host.Host, LocalHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>The pages that may frame the run host: the registry's origin.</summary>
    public static string Ancestors(HttpContext context, RegistryOptions options) =>
        options.PublicUrl is { } url ? Origin(url) : $"http://127.0.0.1:{Port(context)} http://localhost:{Port(context)}";

    [GeneratedRegex("^/(run/.*|api/v2/packages/[^/]+/[^/]+/runnable|v1/packages/[^/]+/[^/]+\\.zip)$")]
    private static partial Regex RunHostPath();

    /// <summary>What the run host answers: GET of the frames' files, the runnable API and archives. Nothing else.</summary>
    public static bool ServedOnRunHost(HttpRequest request) =>
        (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && RunHostPath().IsMatch(request.Path.Value ?? "");

    /// <summary>Refuses a run origin that would put the frames next to the registry.</summary>
    public static void Validate(RegistryOptions options)
    {
        if (options.RunOrigin is not { } origin)
            return;
        if (origin.Scheme is not ("http" or "https") || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.UserInfo.Length > 0)
            throw new InvalidOperationException($"--run-origin must be an origin like https://run.example.org, not {origin}.");
        string registryHost = options.PublicUrl?.Host ?? options.Host;
        if (string.Equals(origin.Host, registryHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"--run-origin {origin} has the registry's own host: the frames would share its cookies. Use another host.");
        }
    }

    public static string Origin(Uri uri) => uri.GetLeftPart(UriPartial.Authority);

    private static int Port(HttpContext context) => context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80);
}

/// <summary>A page's runnable examples: the playground's build, and where its frames come from (the run origin's /run/b/{build}/).</summary>
public sealed record RunPage(RunHost Host, string Frames);
