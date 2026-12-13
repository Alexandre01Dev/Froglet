using Froglet.Hosting;

namespace Froglet.StandardLibrary.Parallel;

/// <summary>
/// <c>std.parallel</c>, written in Froglet itself (<c>parallel.flet</c>, embedded): <c>map</c>, <c>forEach</c>,
/// <c>range</c>, <c>sum</c> and <c>all</c> on a pool of workers, over the built-in <c>Worker</c> and
/// <c>WorkerChannel</c> (FROGLET_SPEC.md §10.6.1). Every host that registers the <c>std</c> module offers it;
/// <c>include std.parallel as parallel</c> brings it in.
/// </summary>
/// <remarks>
/// It is served as a generated module so that it compiles with the program on every backend. Its text never changes
/// for a given Froglet build, so its inputs are a constant.
/// </remarks>
public sealed class StandardParallelModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.parallel";

    private static readonly Lazy<string> Source = new(() =>
        Froglet.ProjectSystem.Bundled.FletBundledCatalog.ReadShippedFile("std.parallel/parallel.flet") ??
        throw new InvalidOperationException("The std.parallel source is missing from the Froglet assembly."));

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module.</summary>
    public static string Text => Source.Value;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], typeof(StandardParallelModule).Assembly.ManifestModule.ModuleVersionId.ToString("N"));

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
