namespace Froglet.Tiering;

/// <summary>Which tier hot functions are moved to.</summary>
public enum FletTierTarget
{
    /// <summary>IL when the process can generate it (a .NET host), else native.</summary>
    Auto,

    /// <summary>Dynamic .NET IL in a collectible assembly.</summary>
    Il,

    /// <summary>Native code from the C backend, built by an external C compiler and loaded as a shared library.</summary>
    Native,

    /// <summary>Nothing moves: every function stays on the virtual machine (calls are still counted).</summary>
    None
}

/// <summary>How a <see cref="FletTieredModule"/> moves hot functions off the virtual machine.</summary>
public sealed class FletTieringOptions
{
    /// <summary>The default <see cref="CallThreshold"/>.</summary>
    public const int DefaultCallThreshold = 1000;

    /// <summary>
    /// How many calls make a function hot: the call that reaches it queues the compilation, and the first call after
    /// the compiled code is published runs it.
    /// </summary>
    public int CallThreshold { get; init; } = DefaultCallThreshold;

    /// <summary>Which tier hot functions go to.</summary>
    public FletTierTarget Target { get; init; } = FletTierTarget.Auto;

    /// <summary>
    /// Whether compilations run on the thread pool (the default) while the virtual machine keeps running the
    /// function, or synchronously inside the call that made it hot — deterministic, for tests and tools.
    /// </summary>
    public bool CompileInBackground { get; init; } = true;

    /// <summary>
    /// The compiler that turns a hot function into an artifact (<see cref="IFletTierCompiler"/>). Null takes the C#
    /// bootstrap for <see cref="Target"/> (<see cref="FletTierCompilers.Bootstrap"/>); a compiler given here decides
    /// the target itself (its <see cref="IFletTierCompiler.Tier"/>).
    /// </summary>
    public IFletTierCompiler? Compiler { get; init; }

    /// <summary>The native tier's C compiler; otherwise FROGLET_CC, CC, then clang, gcc or cc.</summary>
    public string? CCompiler { get; init; }

    /// <summary>Where the native tier caches its libraries; <c>$FROG_HOME/cache/native-tier</c> by default.</summary>
    public string? NativeCacheDirectory { get; init; }

    internal void Validate()
    {
        if (CallThreshold < 1)
            throw new ArgumentOutOfRangeException(nameof(CallThreshold), CallThreshold, "The threshold must be at least 1.");
    }
}
