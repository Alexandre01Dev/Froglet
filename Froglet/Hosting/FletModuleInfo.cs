namespace Froglet.Hosting;

/// <summary>What a host module is: its name, versions, contract file and what it reaches.</summary>
/// <param name="Name">The name Froglet code includes or imports (<c>include http</c>).</param>
/// <param name="Version">The module's own version.</param>
/// <param name="ApiVersion">The host API it was written against.</param>
/// <param name="InterfaceFileName">The <c>.fleti</c> contract describing it, when it ships one.</param>
/// <param name="Capability">
/// What the module's functions reach outside the program, as a <see cref="Froglet.ProjectSystem.FletCapabilities"/>
/// name (<c>net</c>, <c>fs</c>, <c>process</c>, <c>env</c>), or null for a pure module such as <c>std</c>. A library
/// package may include or import the module only when its manifest declares that capability and the project
/// granted it; a module that touches the network, files, processes or the environment must therefore say so here.
/// It may also be a device capability (<c>camera</c>, <c>location</c>…, FROGLET_SPEC.md §15.4.8): an application that
/// uses the module then requests it with a <c>capability</c> line of its manifest (FLET4202).
/// </param>
/// <param name="Platforms">
/// Where the module exists (FROGLET_SPEC.md §15.4.7), as platform names of §15.4.1 separated by commas or blanks
/// (<c>"phone"</c>, <c>"windows, macos"</c>), or null for everywhere. The program of a platform it does not cover has
/// no such module, and using it there is FLET4123.
/// </param>
public sealed record FletModuleInfo(
    string Name,
    Version Version,
    FletApiVersion ApiVersion,
    string? InterfaceFileName = null,
    string? Capability = null,
    string? Platforms = null)
{
    /// <summary>The platforms <see cref="Platforms"/> stands for: every platform when it is null.</summary>
    public FletPlatformSet AvailableOn => Platforms is null
        ? FletPlatformSet.All
        : Platforms.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Aggregate(FletPlatformSet.Empty, (set, name) => set.Union(FletPlatforms.IsTargetName(name) && !FletPlatforms.IsName(name)
                ? FletPlatforms.ExpandTarget(name)
                : FletPlatforms.Expand(name)));
}
