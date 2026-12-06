using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Files;

/// <summary>
/// <c>std.env</c>: the environment variables the project grants. It stands for the <c>env</c> capability (declared by
/// a package, forbidden by <c>forbid env</c>), and each call is checked against the host's
/// <see cref="FletRuntimeGrants"/>: <c>capability env HOME FROG_*</c> grants those names, a trailing <c>*</c> a prefix;
/// any other name fails with FLET3006, whether or not it is set.
/// </summary>
/// <example>
/// <code>
/// include std.env as env;
///
/// print(env.get("HOME") ?? "no home")     // capability env HOME
/// </code>
/// </example>
public sealed class StandardEnvModule : IFletModule
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.env";

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(
        Name,
        new Version(1, 0, 0),
        FletApiVersion.V1,
        Capability: ProjectSystem.FletCapabilities.Env,
        Platforms: "windows, macos, linux, android, ios");

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("get", 1, 1, Get, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "The variable's value, or null when it is not set; fails with FLET3006 for a name not granted.",
                "String?", [new FletNativeParameterInfo("name", FletTypeFacts.String, Description: "The variable's name.")]));
    }

    private static FletCallResult Get(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (values[0].Kind != FletValueKind.String || values[0].AsString() is not { Length: > 0 } name ||
            name.Contains('\0') || name.Contains('='))
        {
            return FletCallResult.Failure("FLET3002", "A variable's name is a non-empty String without '=' or NUL.");
        }
        if (context.Host.Grants.CheckEnv(name) is { } refused)
            return FletCallResult.Failure(FletRuntimeGrants.RefusedCode, refused);
        return FletCallResult.Success(Environment.GetEnvironmentVariable(name) is { } value
            ? FletValue.FromString(value)
            : FletValue.Null);
    }
}
