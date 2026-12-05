using System.Text.RegularExpressions;
using Froglet.Hosting;

namespace Froglet.ProjectSystem;

/// <summary>
/// A device capability of FROGLET_SPEC.md §15.4.8: what an application asks of the system it runs on, which a
/// <c>capability &lt;name&gt; "reason" [options]</c> line of <c>froglet.fletproj</c> requests.
/// </summary>
/// <param name="Name">The name the manifest line uses.</param>
/// <param name="Summary">What the application reaches with it.</param>
/// <param name="Options">The option words the line may carry after the reason.</param>
/// <param name="FreeOptions">
/// How the line's free words are checked, when the capability takes identifiers instead of fixed options
/// (<c>background-tasks</c>: the tasks' identifiers; <c>local-network</c>: Bonjour service types), else null.
/// </param>
/// <param name="ReasonShownOn">The platforms whose system shows the reason when it asks the user (FLET4204).</param>
/// <param name="StoodForByModules">
/// Whether a module stands for it (<see cref="Hosting.FletModuleInfo.Capability"/>): a request that no used module
/// stands for is the warning FLET4203; the others are exempt.
/// </param>
/// <param name="FlatpakCannotDeclare">Whether a Flatpak manifest has no way to declare it (FLET4207).</param>
public sealed record FletDeviceCapability(
    string Name,
    string Summary,
    IReadOnlyList<string> Options,
    Regex? FreeOptions,
    FletPlatformSet ReasonShownOn,
    bool StoodForByModules,
    bool FlatpakCannotDeclare);

/// <summary>The table of device capabilities (FROGLET_SPEC.md §15.4.8) and the host capabilities <c>frog</c> registers.</summary>
/// <example>
/// <code>
/// FletDeviceCapabilities.Find("location")!.Summary              // "the device's position while the app is in use"
/// FletDeviceCapabilities.Find("location")!.Options              // ["approximate"]
/// FletDeviceCapabilities.Find("camera")!.ReasonShownOn.ToString() // "macos, ios": the systems that show the reason
/// FletDeviceCapabilities.Implied("location-background")         // "location-background", "location"
/// </code>
/// </example>
public static class FletDeviceCapabilities
{
    private static readonly FletPlatformSet Apple = FletPlatforms.Expand("ios").Union(FletPlatforms.Expand("macos"));
    private static readonly FletPlatformSet IosOnly = FletPlatforms.Expand("ios");

    /// <summary>The device capabilities, in the order of the spec's table.</summary>
    public static IReadOnlyList<FletDeviceCapability> All { get; } =
    [
        new("camera", "the cameras", [], null, Apple, true, false),
        new("microphone", "audio input", [], null, Apple, true, false),
        new("location", "the device's position while the app is in use", ["approximate"], null, Apple, true, false),
        new("location-background", "the position while the app is in the background", ["approximate"], null, Apple,
            true, false),
        new("photos", "the user's photo library, to read", [], null, Apple, true, false),
        new("photos-add", "the photo library, to add pictures only", [], null, IosOnly, true, false),
        new("notifications", "notifications the app posts", [], null, FletPlatformSet.Empty, true, false),
        new("push", "notifications a server sends", ["development"], null, FletPlatformSet.Empty, false, true),
        new("bluetooth", "Bluetooth devices", [], null, Apple, true, false),
        new("contacts", "the user's contacts, to read", [], null, Apple, true, true),
        new("background-audio", "playing audio in the background", [], null, FletPlatformSet.Empty, false, false),
        new("background-tasks", "work the system schedules in the background", [],
            new Regex(@"^[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z0-9_-]+)+$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking),
            FletPlatformSet.Empty, false, false),
        new("local-network", "devices on the local network, discovery included", [],
            new Regex(@"^_[A-Za-z0-9-]{1,15}\._(tcp|udp)$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking), Apple, false, false),
        // Not a device but the system itself: the programs std.process starts (uname, cmd, sw_vers). No system asks the
        // user, so it needs no reason; the application still requests it, so that what its code may start is written
        // in its manifest.
        new("process", "the system's programs, started by std.process", [], null, FletPlatformSet.Empty, true, false),
        // The same: the machine's processes and their memory, read (never changed) by std.system.
        new("system", "the machine's processes and their memory, read by std.system", [], null, FletPlatformSet.Empty,
            true, false)
    ];

    private static readonly Dictionary<string, FletDeviceCapability> ByName =
        All.ToDictionary(capability => capability.Name, StringComparer.Ordinal);

    /// <summary>
    /// The host capabilities <c>frog</c> registers for a LilyFrame project (<c>lilyframe-host/src/grants.rs</c>): their
    /// words only LilyFrame's host reads.
    /// </summary>
    public static IReadOnlyList<string> LilyFrameHostCapabilities { get; } =
    [
        "fs", "fs-read", "pty", "node", "net", "storage", "clipboard-read", "clipboard-write", "trusted-bytecode",
        "open-external", "plugin", "froglet-native"
    ];

    /// <summary>Whether <paramref name="name"/> is a device capability.</summary>
    public static bool IsDeviceCapability(string name) => ByName.ContainsKey(name);

    /// <summary>The device capability named <paramref name="name"/>, or null.</summary>
    public static FletDeviceCapability? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>The capabilities a request for <paramref name="name"/> also grants: <c>location-background</c> implies <c>location</c>.</summary>
    public static IEnumerable<string> Implied(string name)
    {
        yield return name;
        if (name == "location-background")
            yield return "location";
    }
}
