using Froglet.Hosting;

namespace Froglet.StandardLibrary.Actors;

/// <summary>
/// <c>std.actors</c>, written in Froglet itself (<c>actors.flet</c>, embedded): actors with typed mailboxes, <c>send</c> and <c>call</c>, a <c>Supervisor</c> with restart strategies and a
/// restart budget, and a local registry of actors by name. Every host that registers the
/// <c>std</c> module offers it; <c>import std.actors.{ spawn, send, call, answer, Supervisor }</c> brings it in.
/// </summary>
/// <remarks>
/// Like <c>std.sync</c>, which it is built on, it is served as a generated module so that it compiles with the
/// program on every backend that runs the program's own classes, with nothing native behind it but the host clock
/// (<c>now</c> and <c>sleep</c>). Its text never changes for a given Froglet build, so its inputs are a constant.
/// </remarks>
public sealed class StandardActorsModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.actors";

    private static readonly Lazy<string> Source = new(() =>
    {
        using Stream stream = typeof(StandardActorsModule).Assembly.GetManifestResourceStream(
                "Froglet.StandardLibrary.Actors.actors.flet") ??
            throw new InvalidOperationException("The std.actors source is missing from the Froglet assembly.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    });

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module.</summary>
    public static string Text => Source.Value;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], typeof(StandardActorsModule).Assembly.ManifestModule.ModuleVersionId.ToString("N"));

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
