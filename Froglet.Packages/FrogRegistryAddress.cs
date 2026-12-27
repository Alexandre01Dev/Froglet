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

    /// <summary>
    /// The user's opt-in for plain HTTP to a registry whose address is public: <c>FROG_ALLOW_HTTP_TOKEN</c>, registry
    /// addresses separated by commas. Set by the user, never by a project.
    /// </summary>
    public const string AllowHttpTokenVariable = "FROG_ALLOW_HTTP_TOKEN";

    /// <summary>
    /// How a token may travel to <paramref name="uri"/>. Over plain HTTP the decision is made on the addresses the
    /// host resolves to, never on its name (a <c>.lan</c> or single-label name may resolve anywhere): every address
    /// loopback, silent; every address loopback, private (10/8, 172.16/12, 192.168/16, 100.64/10), link-local or
    /// unique-local, sent with a warning; any other address, or a name that does not resolve, refused — unless the
    /// registry is listed in <see cref="AllowHttpTokenVariable"/>, which sends it with the warning.
    /// </summary>
    /// <param name="uri">Registry URI to classify.</param>
    /// <param name="resolve">The resolver (tests); default <see cref="System.Net.Dns.GetHostAddresses(string)"/>.</param>
    /// <param name="allowed">The opt-in list; default the environment variable.</param>
    public static FrogTokenTransport TransportFor(Uri uri, Func<string, System.Net.IPAddress[]>? resolve = null, string? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.Scheme == Uri.UriSchemeHttps)
            return FrogTokenTransport.Secure;
        if (uri.Scheme != Uri.UriSchemeHttp)
            return FrogTokenTransport.Refused;
        System.Net.IPAddress[] addresses;
        string host = uri.IdnHost.Trim('[', ']');
        if (System.Net.IPAddress.TryParse(host, out System.Net.IPAddress? literal))
            addresses = [literal];
        else
        {
            try
            {
                addresses = (resolve ?? System.Net.Dns.GetHostAddresses)(host);
            }
            catch (Exception exception) when (exception is System.Net.Sockets.SocketException or ArgumentException)
            {
                addresses = [];
            }
        }
        if (addresses.Length > 0 && addresses.All(System.Net.IPAddress.IsLoopback))
            return FrogTokenTransport.Loopback;
        if (addresses.Length > 0 && addresses.All(address => System.Net.IPAddress.IsLoopback(address) || IsLocalNetworkAddress(address)))
            return FrogTokenTransport.LocalNetwork;
        string? normal = Normalize(uri.AbsoluteUri, out _);
        string list = allowed ?? Environment.GetEnvironmentVariable(AllowHttpTokenVariable) ?? "";
        bool optedIn = normal is not null && list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(entry => Normalize(entry, out _) is { } listed &&
                          (normal == listed || normal.StartsWith(listed + "/", StringComparison.Ordinal)));
        return optedIn ? FrogTokenTransport.LocalNetwork : FrogTokenTransport.Refused;
    }

    /// <summary>
    /// A private (10/8, 172.16/12, 192.168/16), shared (100.64/10, VPNs such as Tailscale) or link-local (169.254/16)
    /// IPv4 address, or a unique-local, site-local or link-local IPv6 one. Loopback is not: it is this machine.
    /// </summary>
    public static bool IsLocalNetworkAddress(System.Net.IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6SiteLocal;
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return false;
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
               (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
               (bytes[0] == 192 && bytes[1] == 168) ||
               (bytes[0] == 100 && bytes[1] is >= 64 and <= 127) ||
               (bytes[0] == 169 && bytes[1] == 254);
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
