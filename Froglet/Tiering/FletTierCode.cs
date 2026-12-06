using Froglet.Runtime;

namespace Froglet.Tiering;

/// <summary>Where a function runs under tiered loading.</summary>
public enum FletTier
{
    /// <summary>On the virtual machine: tier 0, where every function starts.</summary>
    VirtualMachine,

    /// <summary>As dynamic .NET IL, in a collectible assembly.</summary>
    Il,

    /// <summary>As native code built by the C backend, in a shared library.</summary>
    Native
}

/// <summary>
/// One function compiled for a tier above the virtual machine. It is called on the virtual machine's thread only, and
/// disposed once nothing can call it any more.
/// </summary>
internal abstract class FletTierCode : IDisposable
{
    protected FletTierCode(FletTierCandidate candidate) => Candidate = candidate;

    /// <summary>The function and how its values cross.</summary>
    public FletTierCandidate Candidate { get; }

    /// <summary>The tier the code runs on.</summary>
    public abstract FletTier Tier { get; }

    /// <summary>
    /// Runs the function. False when it did not succeed for any reason — a runtime error, the budget, the stack, a
    /// value that does not convert — in which case nothing the program can see has changed (the function is pure)
    /// and the caller runs it on the virtual machine instead.
    /// </summary>
    public abstract bool TryInvoke(
        ReadOnlySpan<FletValue> arguments, long instructionsLeft, out FletValue result, out long instructionsSpent);

    public abstract void Dispose();
}
