namespace Froglet.Registry.Web;

/// <summary>
/// Who a package belongs to, as the cards show it, and the round avatar drawn for them. No picture is fetched: the
/// avatar is the owner's initial on a colour chosen from their name, the same on every page and every visit.
/// </summary>
public static class PackageOwner
{
    /// <summary>The avatar colours, as the MOSS style <c>avatar</c> names its tones.</summary>
    public static readonly IReadOnlyList<string> Tones = ["green", "blue", "violet", "amber", "plain"];

    /// <summary>
    /// The owner of <paramref name="package"/>: the part before the dot of an <c>owner.name</c>, else the package's
    /// first owner account (<paramref name="firstOwner"/>), else nobody (empty).
    /// </summary>
    public static string Of(string package, string? firstOwner)
    {
        int dot = package.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0)
            return package[..dot];
        return firstOwner ?? "";
    }

    /// <summary>The letter on the avatar: the owner's first letter, upper case; empty for nobody.</summary>
    public static string Initial(string owner) =>
        owner.Length == 0 ? "" : char.ToUpperInvariant(owner[0]).ToString();

    /// <summary>
    /// The avatar's colour, one of <see cref="Tones"/>, from the owner's name (FNV-1a over its UTF-8 bytes): stable,
    /// and spread so that two owners side by side seldom share one.
    /// </summary>
    public static string Tone(string owner)
    {
        uint hash = 2166136261;
        foreach (byte b in System.Text.Encoding.UTF8.GetBytes(owner))
            hash = (hash ^ b) * 16777619;
        return Tones[(int)(hash % (uint)Tones.Count)];
    }
}
