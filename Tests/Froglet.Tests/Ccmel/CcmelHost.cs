using Froglet.Hosting;
using Froglet.StandardLibrary;
using Froglet.Tests.SelfHost;

namespace Froglet.Tests.Ccmel;

/// <summary>
/// The host CCMEL (Tools/Ccmel, the Froglet compiler written in Froglet) compiles against: the host of the self-host
/// parity tests without Fory (whose generated modules the port cannot run, FLETSH04) plus <c>std.fs</c> and <c>std.env</c>, which CCMEL reads and writes its files through, for the
/// Windows platform whatever machine writes it, so that the committed surface is the same everywhere.
/// </summary>
internal static class CcmelHost
{
    /// <summary>Where the committed surface lives, from the repository's root.</summary>
    public static readonly string SurfacePath = Path.Combine("Tools", "Ccmel", "host-surface.txt");

    public static FletHost Create(TextWriter output) =>
        new FletHostBuilder()
            .ForPlatform("windows")
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Http.HttpFletModule(new FletEventLoop(), output))
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule())
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            .AddModule(new Froglet.StandardLibrary.Files.StandardFsModule())
            .AddModule(new Froglet.StandardLibrary.Files.StandardEnvModule())
            .AllowNativeLibraries()
            .Build();

    /// <summary>The surface text of <see cref="Create"/>, as FletSelfHostHostSurface writes it.</summary>
    public static string Surface() => FletSelfHostHostSurface.Write(Create(TextWriter.Null));
}
