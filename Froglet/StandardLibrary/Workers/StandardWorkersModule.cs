using Froglet.Hosting;

namespace Froglet.StandardLibrary.Workers;

/// <summary>
/// <c>std.workers</c>, written in Froglet itself (<c>workers.flet</c>, embedded): the <c>Affinity</c> a worker asks for
/// and <c>bands</c>, which splits a range of indices between workers. <c>Worker</c> and <c>WorkerChannel</c> themselves
/// are built in (<see cref="StandardWorkers"/>), as <c>Future</c> is. Every host that registers the <c>std</c> module
/// offers it; <c>import std.workers.{ Affinity, bands }</c> brings it in.
/// </summary>
/// <remarks>
/// It is served as a generated module so that it compiles with the program on every backend. Its text never changes
/// for a given Froglet build, so its inputs are a constant.
/// </remarks>
public sealed class StandardWorkersModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.workers";

    private static readonly Lazy<string> Source = new(() =>
    {
        using Stream stream = typeof(StandardWorkersModule).Assembly.GetManifestResourceStream(
                "Froglet.StandardLibrary.Workers.workers.flet") ??
            throw new InvalidOperationException("The std.workers source is missing from the Froglet assembly.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    });

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module.</summary>
    public static string Text => Source.Value;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], typeof(StandardWorkersModule).Assembly.ManifestModule.ModuleVersionId.ToString("N"));

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
