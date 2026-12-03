using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Froglet.Registry.Web;

/// <summary>
/// The playground this registry serves for runnable examples, as pages refer to it: a build id that changes whenever
/// one of its files (or Monaco's) changes, so everything under <c>/run/b/{build}/</c> can be cached as immutable, and
/// the bytes a reader's first Run downloads (shown on the Run button). Computed once, when first asked.
/// </summary>
public sealed record RunHost(string Build, long Bytes)
{
    /// <summary>The folder pages load the playground from.</summary>
    public string Base => $"/run/b/{Build}/";

    /// <summary>What the first Run fetches besides the runtime's own files: the frame and its scripts.</summary>
    private static readonly string[] FirstRunFiles =
    [
        "froglet-runnable.js", "froglet-embed.js", "runtime.html", "runtime-frame.js", "froglet-playground.js",
        "froglet-worker.js", "froglet-runtime.js",
    ];

    public static RunHost? Of(string? playground, string? monaco)
    {
        if (playground is null || !Directory.Exists(playground))
            return null;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Add(hash, "playground", playground);
        if (monaco is not null && Directory.Exists(monaco))
            Add(hash, "monaco", monaco);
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
