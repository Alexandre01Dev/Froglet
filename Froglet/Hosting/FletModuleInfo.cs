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
/// </param>
public sealed record FletModuleInfo(
    string Name,
    Version Version,
    FletApiVersion ApiVersion,
    string? InterfaceFileName = null,
    string? Capability = null);
