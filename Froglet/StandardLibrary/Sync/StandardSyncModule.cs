using Froglet.Hosting;

namespace Froglet.StandardLibrary.Sync;

/// <summary>
/// <c>std.sync</c>, written in Froglet itself (<c>sync.flet</c>, embedded): <c>Semaphore</c>, <c>Permit</c>,
/// <c>Channel</c> and <c>Received</c>, for async functions that share one thread. Every host that registers the
/// <c>std</c> module offers it; <c>import std.sync.{ Semaphore, Channel }</c> brings it in.
/// </summary>
/// <remarks>
/// It is served as a generated module so that it compiles with the program, on every backend that runs the
/// program's own classes, with nothing native behind it. Its text never changes for a given Froglet build, so its
/// inputs are a constant.
/// </remarks>
public sealed class StandardSyncModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.sync";

    private static readonly Lazy<string> Source = new(() =>
        Froglet.ProjectSystem.Bundled.FletBundledCatalog.ReadShippedFile("std.sync/sync.flet") ??
        throw new InvalidOperationException("The std.sync source is missing from the Froglet assembly."));

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module.</summary>
    public static string Text => Source.Value;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], typeof(StandardSyncModule).Assembly.ManifestModule.ModuleVersionId.ToString("N"));

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
