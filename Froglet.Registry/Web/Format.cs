using System.Globalization;
using Froglet.Packages;

namespace Froglet.Registry.Web;

/// <summary>How the pages write dates, sizes and counts.</summary>
public static class Format
{
    public static string Date(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Day(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Ago(long milliseconds)
    {
        TimeSpan age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        return FrogFormat.Age(age) + " ago";
    }

    /// <summary>"812 B", "4.2 KB", "1.3 MB": a file's size.</summary>
    public static string Bytes(long value) => value switch
    {
        < 1024 => value.ToString(CultureInfo.InvariantCulture) + " B",
        < 1024 * 1024 => (value / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        _ => (value / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
    };

    /// <summary>A count for people: 1,234 · 12.3k · 4.5M.</summary>
    public static string Count(long value) => value switch
    {
        < 10_000 => value.ToString("N0", CultureInfo.InvariantCulture),
        < 1_000_000 => (value / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k",
        _ => (value / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M",
    };
}
