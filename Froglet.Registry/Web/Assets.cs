using System.Reflection;
using System.Security.Cryptography;

namespace Froglet.Registry.Web;

/// <summary>The site's static files: the scripts that enrich pages, embedded in the binary.</summary>
public static class Assets
{
    private static readonly Dictionary<string, (byte[] Bytes, string Type, string Version)> Files = Load();

    private static Dictionary<string, (byte[], string, string)> Load()
    {
        Dictionary<string, (byte[], string, string)> files = new(StringComparer.Ordinal);
        Assembly assembly = typeof(Assets).Assembly;
        foreach ((string name, string type) in new[]
                 {
                     ("app.js", "text/javascript; charset=utf-8"), ("theme-init.js", "text/javascript; charset=utf-8"),
                 })
        {
            using Stream stream = assembly.GetManifestResourceStream("frogpkg.assets." + name) ??
                throw new InvalidOperationException($"The embedded asset {name} is missing.");
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            byte[] bytes = copy.ToArray();
            files[name] = (bytes, type, Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant());
        }
        return files;
    }

    public static (byte[] Bytes, string Type)? Get(string name) =>
        Files.TryGetValue(name, out var file) ? (file.Bytes, file.Type) : null;

    /// <summary>The URL of an asset with its content hash, so it can be cached for a year and still change.</summary>
    public static string Url(string path, string name) => $"{path}?v={Files[name].Version}";
}

