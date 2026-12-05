using System.Reflection;
using System.Text.RegularExpressions;
using Froglet.Compilation.Foreign;
using Froglet.Compilation.Platforms;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The patterns that read project files, manifests and package versions run in bounded time: on the linear,
/// non-backtracking engine, or with a match timeout.
/// </summary>
public sealed class RegexBoundsTests
{
    [Theory]
    [InlineData(typeof(FletForeignLanguages))]
    [InlineData(typeof(FletPlatformFile))]
    [InlineData(typeof(FletSemanticVersion))]
    [InlineData(typeof(FletAppSettingsSchema))]
    public void StaticPatternsAreBounded(Type owner)
    {
        Regex[] patterns = owner.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(field => field.FieldType == typeof(Regex))
            .Select(field => (Regex)field.GetValue(null)!)
            .ToArray();
        Assert.NotEmpty(patterns);
        Assert.All(patterns, AssertBounded);
    }

    [Fact]
    public void DeviceCapabilityOptionPatternsAreBounded()
    {
        Regex[] patterns = FletDeviceCapabilities.All.Select(capability => capability.FreeOptions).OfType<Regex>().ToArray();
        Assert.NotEmpty(patterns);
        Assert.All(patterns, AssertBounded);
    }

    [Fact]
    public void GeneratedInputGlobsAreBounded()
    {
        MethodInfo glob = typeof(FletGeneratedModuleInputs).GetMethod("GlobToRegex", BindingFlags.Static | BindingFlags.NonPublic)!;
        AssertBounded((Regex)glob.Invoke(null, ["assets/**/*.png"])!);
    }

    internal static void AssertBounded(Regex pattern) =>
        Assert.True((pattern.Options & RegexOptions.NonBacktracking) != 0 || pattern.MatchTimeout != Regex.InfiniteMatchTimeout,
            $"The pattern {pattern} has neither the non-backtracking engine nor a timeout.");
}
