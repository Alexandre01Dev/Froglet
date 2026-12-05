namespace Froglet.ProjectSystem;

/// <summary>
/// What a library package's own code may reach outside the program: the network, files, processes, the
/// environment, native code. A package declares them in its manifest (<c>capabilities net fs</c>), the project
/// grants them when it adds the package (<c>frog.lock</c> records the grant), and the compiler refuses package
/// code that reaches a host module or an <c>extern</c> outside them. Froglet has no reflection, no <c>eval</c> and
/// no dynamic import, so everything a module can reach is written in its <c>include</c>, <c>import</c> and
/// <c>extern</c> declarations and in its manifest's <c>include</c> lines: the check is complete at compile time.
/// </summary>
/// <remarks>
/// Which construct needs which capability:
/// <list type="table">
/// <item><term><see cref="Net"/></term><description>a host module whose <see cref="Hosting.FletModuleInfo.Capability"/> is <c>net</c>: <c>http</c> today; <c>std.net</c>, <c>std.tls</c> and a <c>fetch</c> client when they exist</description></item>
/// <item><term><see cref="Fs"/></term><description>a module declaring <c>fs</c> (a future <c>std.fs</c>)</description></item>
/// <item><term><see cref="Process"/></term><description>a module declaring <c>process</c> (a future <c>std.process</c>)</description></item>
/// <item><term><see cref="Env"/></term><description>a module declaring <c>env</c> (environment variables)</description></item>
/// <item><term><see cref="System"/></term><description>a module declaring <c>system</c>: <c>std.system</c>, which reads the machine's processes and their memory</description></item>
/// <item><term><see cref="Ffi"/></term><description>any <c>extern "library" fun …</c> declaration: native code can do everything the others guard</description></item>
/// </list>
/// <c>std</c> (and <c>std.sync</c>) need none: computing, collections, text, <c>print</c>. A module that does not
/// declare a capability is pure for this check, so a host module that reaches the outside world must declare one.
/// </remarks>
public static class FletCapabilities
{
    public const string Net = "net";
    public const string Fs = "fs";
    public const string Process = "process";
    public const string Env = "env";
    public const string Ffi = "ffi";
    public const string System = "system";

    /// <summary>
    /// Every capability, in the order they are documented and printed: the six above, then the device capabilities
    /// (FROGLET_SPEC.md §15.4.8), which a package whose code reaches a camera or a position declares the same way.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
        [Net, Fs, Process, Env, Ffi, System, .. FletDeviceCapabilities.All.Select(capability => capability.Name)
            .Where(name => name is not (Net or Fs or Process or Env or Ffi or System))];

    public static bool IsKnown(string? name) => name is not null && All.Contains(name, StringComparer.Ordinal);

    /// <summary>A short explanation for people deciding whether to grant it.</summary>
    public static string Describe(string capability) => capability switch
    {
        Net => "network access: servers, sockets, HTTP",
        Fs => "reading and writing files",
        Process => "starting programs",
        Env => "reading environment variables",
        Ffi => "native code through extern, which can do anything the program can",
        System => "reading the processes running on the machine and what memory each holds",
        _ => FletDeviceCapabilities.Find(capability)?.Summary ?? capability
    };

    /// <summary>Sorts capability names in documented order, dropping duplicates.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string>? capabilities)
    {
        if (capabilities is null)
            return [];
        HashSet<string> set = new(capabilities, StringComparer.Ordinal);
        List<string> ordered = All.Where(set.Contains).ToList();
        ordered.AddRange(set.Where(name => !IsKnown(name)).Order(StringComparer.Ordinal));
        return ordered;
    }

    /// <summary>The capabilities of <paramref name="wanted"/> that <paramref name="granted"/> lacks, in documented order.</summary>
    public static IReadOnlyList<string> Missing(IEnumerable<string> wanted, IEnumerable<string> granted)
    {
        HashSet<string> have = new(granted, StringComparer.Ordinal);
        return Normalize(wanted.Where(name => !have.Contains(name)));
    }
}
