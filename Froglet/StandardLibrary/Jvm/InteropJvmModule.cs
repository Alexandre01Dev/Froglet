using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Jvm;

/// <summary>
/// <c>interop.jvm</c>: what the Java side hands a Froglet program that runs on the JVM (Docs/froglet/java.md, "Java's
/// parameters"): the command line's arguments, system properties (<c>-Dkey=value</c>), the environment and the JVM's
/// own facts. It exists on the jvm target only (FROGLET_SPEC.md §15.4.16): common code reaches it from a
/// <c>when target</c> jvm arm, an <c>@target(jvm)</c> variant or a <c>target jvm</c> file. Tools/FletJvm compiles each
/// call to the static method of <c>dev.froglet.jvm.JvmHost</c> of the same name; these bodies answer the same
/// questions for a jvm program checked or run on Froglet's own virtual machine (the process, not a JVM).
/// </summary>
public sealed class InteropJvmModule : IFletModule
{
    /// <summary>The module's name: <c>include interop.jvm</c>, then <c>jvm.property("app.mode", "dev")</c>.</summary>
    public const string Name = "interop.jvm";

    private static long s_identity = 0x4A_564D_0000_0000;
    private readonly IReadOnlyList<string> _arguments;

    /// <summary>A module for a program started with <paramref name="arguments"/>.</summary>
    public InteropJvmModule(IReadOnlyList<string>? arguments = null) => _arguments = arguments ?? [];

    /// <inheritdoc />
    /// <remarks>It reads environment variables (<c>env</c>), so it declares <c>env</c>: a package reaches it only with that grant.</remarks>
    public FletModuleInfo Info { get; } = new(Name, new Version(1, 0, 0), FletApiVersion.V1,
        Capability: Froglet.ProjectSystem.FletCapabilities.Env, Platforms: FletPlatforms.Jvm);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("args", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromList(new FletList(Interlocked.Increment(ref s_identity),
                    _arguments.Select(FletValue.FromString).ToArray()))),
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("The program's arguments: what follows the jar on java's command line.", "List<String>", []));
        module.NativeFunction("property", 2, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> values) => FletCallResult.Success(values[1]),
            realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("A system property (java -Dname=value), or the fallback when it is not set.",
                FletTypeFacts.String,
                [
                    new FletNativeParameterInfo("name", FletTypeFacts.String, Description: "The property, such as app.mode or user.home."),
                    new FletNativeParameterInfo("fallback", FletTypeFacts.String, Description: "The answer when it is not set.")
                ]));
        module.NativeFunction("env", 2, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> values) =>
                FletCallResult.Success(Environment.GetEnvironmentVariable(values[0].AsString()) is { } value
                    ? FletValue.FromString(value)
                    : values[1]),
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("An environment variable, or the fallback when it is not set.", FletTypeFacts.String,
                [
                    new FletNativeParameterInfo("name", FletTypeFacts.String, Description: "The variable, such as HOME."),
                    new FletNativeParameterInfo("fallback", FletTypeFacts.String, Description: "The answer when it is not set.")
                ]));
        module.NativeFunction("version", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromString("")),
            realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("The Java version the program runs on (java.version, such as 25); empty off the JVM.",
                FletTypeFacts.String, []));
        module.NativeFunction("vendor", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromString("")),
            realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Who made that Java (java.vendor); empty off the JVM.", FletTypeFacts.String, []));
        module.NativeFunction("maxMemory", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromInteger(0)),
            realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("The most memory the JVM may use, in bytes (-Xmx); 0 off the JVM.", FletTypeFacts.Int, []));
    }
}
