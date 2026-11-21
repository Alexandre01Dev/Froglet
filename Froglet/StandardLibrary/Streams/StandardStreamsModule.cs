using Froglet.Hosting;

namespace Froglet.StandardLibrary.Streams;

/// <summary>
/// <c>std.streams</c>, written in Froglet itself (<c>streams.flet</c>, embedded): typed streams over bounded channels with backpressure, and the operators <c>map</c>, <c>filter</c>,
/// <c>mapAsync</c>, <c>take</c>, <c>merge</c>, <c>debounce</c> and <c>throttle</c>. Every host that registers the
/// <c>std</c> module offers it; <c>import std.streams.{ Stream, generate, map, debounce }</c> brings it in.
/// </summary>
/// <remarks>
/// Like <c>std.sync</c>, which it is built on, it is served as a generated module so that it compiles with the
/// program on every backend that runs the program's own classes, with nothing native behind it but the host clock
/// (<c>now</c> and <c>sleep</c>). Its text never changes for a given Froglet build, so its inputs are a constant.
/// </remarks>
public sealed class StandardStreamsModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.streams";

    private static readonly Lazy<string> Source = new(() =>
    {
        using Stream stream = typeof(StandardStreamsModule).Assembly.GetManifestResourceStream(
                "Froglet.StandardLibrary.Streams.streams.flet") ??
            throw new InvalidOperationException("The std.streams source is missing from the Froglet assembly.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    });

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module.</summary>
    public static string Text => Source.Value;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], typeof(StandardStreamsModule).Assembly.ManifestModule.ModuleVersionId.ToString("N"));

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}
