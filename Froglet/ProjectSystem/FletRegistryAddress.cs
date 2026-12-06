namespace Froglet.ProjectSystem;

/// <summary>
/// The address of an HTTP registry, normalised so that two spellings of one registry compare equal and a token stored
/// for one address is never sent to another. Normal form: scheme and host in lowercase (the host in its IDN form), the
/// default port left out, the path without its trailing '/'. User information, a query or a fragment are refused: a
/// token or a password must never travel inside an address that a manifest or a lock records.
/// </summary>
public static class FletRegistryAddress
{
    /// <summary>Whether <paramref name="location"/> names an HTTP registry rather than a folder.</summary>
    public static bool IsHttp(string? location) =>
        location is not null &&
        (location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
         location.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    /// <summary>The normal form of an HTTP registry address, or null with the reason it is refused.</summary>
    public static string? Normalize(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2048 || text.Any(char.IsControl) || text.Contains(' '))
        {
            error = "a registry address is an http(s) URL without spaces";
            return null;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            // The value is not echoed (it may be a token given in the wrong place); only a well-formed scheme is named.
            int colon = text.IndexOf("://", StringComparison.Ordinal);
            string scheme = colon > 0 ? text[..colon] : "";
            bool named = scheme.Length is > 0 and <= 12 && char.IsAsciiLetter(scheme[0]) &&
                         scheme.All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '-' or '.');
            error = "the address is not a valid http or https URL" +
                    (named && !scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && !scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
                        ? $" ({scheme.ToLowerInvariant()}: is another scheme)"
                        : " (the value is not shown, in case it is a token)");
            return null;
        }
        if (uri.UserInfo.Length > 0 || text.Contains('@'))
        {
            error = $"'{Redact(text)}' carries a user name or password: give the token with frog login, never in the address";
            return null;
        }
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0 || text.Contains('?') || text.Contains('#'))
        {
            error = $"'{Redact(text)}' has a query or a fragment: a registry address is a plain URL";
            return null;
        }
        if (uri.IdnHost.Length == 0)
        {
            error = $"'{Redact(text)}' names no host";
            return null;
        }
        string path = uri.AbsolutePath.TrimEnd('/');
        string port = uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string host = uri.HostNameType == UriHostNameType.IPv6 ? "[" + uri.IdnHost.Trim('[', ']') + "]" : uri.IdnHost;
        return uri.Scheme.ToLowerInvariant() + "://" + host.ToLowerInvariant() + port + path;
    }

    /// <summary>The text with anything that looks like credentials or a query cut out, for messages.</summary>
    public static string Redact(string text)
    {
        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        int at = text.LastIndexOf('@');
        string result = scheme >= 0 && at > scheme ? text[..(scheme + 3)] + "…@" + text[(at + 1)..] : text;
        int query = result.IndexOfAny(['?', '#']);
        return query >= 0 ? result[..query] + "…" : result;
    }

    /// <summary>
    /// A registry name of <c>registries { }</c>: lowercase letters, digits, '_' and '-', starting with a letter, at most
    /// 64 characters; <c>path</c>, <c>git</c> and <c>default</c> are reserved (they would read as another source).
    /// </summary>
    public static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= 64 } && name[0] is >= 'a' and <= 'z' &&
        name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-') &&
        name is not ("path" or "git" or "default");
}
