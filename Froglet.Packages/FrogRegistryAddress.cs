namespace Froglet.Packages;

/// <summary>
/// The identity of an HTTP registry: its address, normalised so that two spellings of one registry compare equal and
/// a token stored for one address is never sent to another. Normal form: scheme and host in lowercase (the host in its
/// IDN form), the default port left out, the path without its trailing '/', no user information, query or fragment
/// (refused: a token or a password must never travel inside an address that a manifest or a lock records).
/// </summary>
public static class FrogRegistryAddress
{
    /// <summary>Whether <paramref name="location"/> names an HTTP registry rather than a folder.</summary>
    public static bool IsHttp(string? location) => ProjectSystem.FletRegistryAddress.IsHttp(location);

    /// <summary>The normal form of an HTTP registry address, or null with the reason it is refused.</summary>
    public static string? Normalize(string? text, out string? error) => ProjectSystem.FletRegistryAddress.Normalize(text, out error);

    /// <summary>The normal form, or a <see cref="FrogPackageException"/>.</summary>
    public static string NormalizeOrThrow(string text) =>
        Normalize(text, out string? error) ?? throw new FrogPackageException($"Invalid registry address: {error}.");

    /// <summary>Whether two addresses name the same registry (both normalised; an invalid one matches nothing).</summary>
    public static bool Same(string? left, string? right) =>
        Normalize(left, out _) is { } a && Normalize(right, out _) is { } b && string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>Scheme, host and port: where a request goes, whatever its path.</summary>
    public static string Origin(Uri uri) =>
        uri.Scheme.ToLowerInvariant() + "://" + uri.IdnHost.ToLowerInvariant() + ":" +
        uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>How a token may travel to <paramref name="uri"/>.</summary>
    public static FrogTokenTransport TransportFor(Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps)
            return FrogTokenTransport.Secure;
        if (uri.Scheme != Uri.UriSchemeHttp)
            return FrogTokenTransport.Refused;
        if (uri.IsLoopback)
            return FrogTokenTransport.Loopback;
        return FrogToolchain.IsLocalNetworkHost(uri) ? FrogTokenTransport.LocalNetwork : FrogTokenTransport.Refused;
    }

    /// <summary>The address with anything that looks like credentials cut out, for messages.</summary>
    public static string Redact(string text) => ProjectSystem.FletRegistryAddress.Redact(text);
}

/// <summary>How a token may be sent to an address.</summary>
public enum FrogTokenTransport
{
    /// <summary>Not at all: plain HTTP to a host on the internet, where anyone on the way reads it.</summary>
    Refused,

    /// <summary>HTTPS.</summary>
    Secure,

    /// <summary>Plain HTTP to this machine: nothing leaves it.</summary>
    Loopback,

    /// <summary>Plain HTTP to a private address: sent, with a warning (anyone on that network can read it).</summary>
    LocalNetwork
}
