using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Froglet.Compilation.Python;

/// <summary>
/// A wheel (PEP 427, PEP 491): the zip pip installs, written without any Python tool. The library's wheel is pure
/// (<c>py3-none-any</c>): its native engine comes from the <c>froglet-runtime</c> wheel it requires, built once per
/// platform by <c>Tools/FrogPython/scripts/build_runtime_wheel.py</c>.
/// </summary>
/// <example>
/// <code>
/// byte[] wheel = FletPythonWheel.Write("scoring", "0.1.0", "Scores of a jumping contest.", files, ["froglet-runtime>=0.1"]);
/// File.WriteAllBytes(FletPythonWheel.FileName("scoring", "0.1.0"), wheel);   // scoring-0.1.0-py3-none-any.whl
/// </code>
/// </example>
public static class FletPythonWheel
{
    /// <summary>The runtime every generated package imports, as a requirement.</summary>
    public const string RuntimeRequirement = "froglet-runtime>=0.1";

    /// <summary>The wheel's file name: the distribution's name normalised (<c>my-lib</c> → <c>my_lib</c>).</summary>
    public static string FileName(string distribution, string version, string tag = "py3-none-any") =>
        $"{Normalize(distribution)}-{version}-{tag}.whl";

    private static string Normalize(string name)
    {
        StringBuilder builder = new();
        foreach (char character in name)
            builder.Append(char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '_');
        return builder.ToString();
    }

    /// <summary>
    /// The wheel of <paramref name="files"/> (paths relative to site-packages, '/' separated) with its
    /// <c>.dist-info</c>: METADATA, WHEEL and RECORD. Entries are sorted and dated 1980-01-01, so the same input
    /// gives the same bytes.
    /// </summary>
    public static byte[] Write(string distribution, string version, string? summary,
        IReadOnlyDictionary<string, byte[]> files, IReadOnlyList<string> requirements, string tag = "py3-none-any")
    {
        ArgumentNullException.ThrowIfNull(files);
        string info = $"{Normalize(distribution)}-{version}.dist-info";
        StringBuilder metadata = new();
        metadata.Append("Metadata-Version: 2.1\n");
        metadata.Append("Name: ").Append(distribution).Append('\n');
        metadata.Append("Version: ").Append(version).Append('\n');
        if (!string.IsNullOrWhiteSpace(summary))
            metadata.Append("Summary: ").Append(summary.Split('\n')[0].Trim()).Append('\n');
        metadata.Append("Requires-Python: >=3.9\n");
        foreach (string requirement in requirements)
            metadata.Append("Requires-Dist: ").Append(requirement).Append('\n');
        string wheel = "Wheel-Version: 1.0\nGenerator: frog build --python\nRoot-Is-Purelib: " +
            (tag.EndsWith("-any", StringComparison.Ordinal) ? "true" : "false") + "\nTag: " + tag + "\n";

        SortedDictionary<string, byte[]> entries = new(StringComparer.Ordinal);
        foreach ((string path, byte[] bytes) in files)
            entries[path.Replace('\\', '/')] = bytes;
        entries[$"{info}/METADATA"] = Encoding.UTF8.GetBytes(metadata.ToString());
        entries[$"{info}/WHEEL"] = Encoding.UTF8.GetBytes(wheel);
        StringBuilder record = new();
        foreach ((string path, byte[] bytes) in entries)
        {
            string hash = Convert.ToBase64String(SHA256.HashData(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            record.Append(Csv(path)).Append(",sha256=").Append(hash).Append(',').Append(bytes.Length).Append('\n');
        }
        record.Append(info).Append("/RECORD,,\n");
        entries[$"{info}/RECORD"] = Encoding.UTF8.GetBytes(record.ToString());

        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            // RECORD last, as pip expects the dist-info at the end.
            foreach ((string path, byte[] bytes) in entries.Where(entry => !entry.Key.EndsWith("/RECORD", StringComparison.Ordinal))
                         .Append(new KeyValuePair<string, byte[]>($"{info}/RECORD", entries[$"{info}/RECORD"])))
            {
                ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using Stream output = entry.Open();
                output.Write(bytes);
            }
        }
        return stream.ToArray();
    }

    private static string Csv(string value) =>
        value.Contains(',', StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal)
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
}
