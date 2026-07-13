namespace Froglet.Hosting;

public sealed record FletModuleInfo(
    string Name,
    Version Version,
    FletApiVersion ApiVersion,
    string? InterfaceFileName = null);
