namespace Froglet.Registry.Security;

/// <summary>URLs that can be placed in an <c>href</c> or <c>src</c> attribute.</summary>
public static class SafeUrl
{
    /// <summary>
    /// An absolute <c>http</c> or <c>https</c> URL from untrusted text (a manifest's upstream, a README link), or
    /// null: <c>javascript:</c>, <c>data:</c>, <c>vbscript:</c>, protocol-relative <c>//host</c>, URLs with control
    /// characters or credentials, and anything that does not parse are refused.
    /// </summary>
    public static string? External(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2048)
            return null;
        string trimmed = text.Trim();
        if (trimmed.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            return null;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            return null;
        if (uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.Host.Length == 0)
            return null;
        return uri.AbsoluteUri;
    }

    /// <summary>A path inside the registry made of encoded segments: <c>/packages/json/1.0.0</c>.</summary>
    public static string Path(params string[] segments) =>
        "/" + string.Join('/', segments.Select(Uri.EscapeDataString));
}
