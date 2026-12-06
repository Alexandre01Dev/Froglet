using System.Reflection;
using Froglet.Bytecode;
using Froglet.Hosting;

namespace Froglet.Tiering;

/// <summary>What a tier compiler is asked to compile: one function of a module, and everything it calls.</summary>
/// <param name="Module">
/// The module as bytecode. Bytecode is the IR every compiler shares: the C# compiler and the self-hosted one both
/// produce it, and both virtual machines run it.
/// </param>
/// <param name="Host">The host the module was compiled for: its natives and their descriptors.</param>
/// <param name="Candidate">The function, and how its values cross (<see cref="FletTierEligibility"/>).</param>
public sealed record FletTierRequest(BytecodeModule Module, FletHost Host, FletTierCandidate Candidate);

/// <summary>
/// What a tier compiler produces: code that tiered loading can load, run and unload without knowing which compiler
/// made it (Docs/froglet/tiered-loading.md, "Which compiler the process holds").
/// </summary>
public abstract record FletTierArtifact;

/// <summary>
/// An IL tier artifact: a static method in a <b>collectible</b> assembly, whose parameters are the CLR forms of the
/// candidate's kinds (<c>long</c>, <c>double</c>, <c>bool</c>, <c>string</c>) and whose return type is the result's
/// (<c>void</c> for Void). A failure is any exception; it leaves the call to the virtual machine.
/// </summary>
/// <param name="Entry">The method; it must be static and its assembly collectible, or loading refuses it.</param>
/// <param name="SetFuel">Called before each call with what is left of the budget, when the code is metered.</param>
/// <param name="FuelSpent">Read after a successful call: what the code charged, when the code is metered.</param>
public sealed record FletIlTierArtifact(MethodInfo Entry, Action<long>? SetFuel = null, Func<long>? FuelSpent = null)
    : FletTierArtifact;

/// <summary>
/// A native tier artifact: one C11 translation unit that defines the uniform entry points
/// <c>flet_tier_call</c> and <c>flet_tier_release</c> (FletNativeTier.cs), and the files it includes. Building it
/// (an external C compiler), caching, loading (dlopen / LoadLibrary) and unloading are tiered loading's.
/// </summary>
/// <param name="TranslationUnit">The unit, built into a shared library on its own.</param>
/// <param name="SupportFiles">The files written beside it, by name (CCMEL's <c>froglet-rt.h</c> and <c>froglet-rt.c</c>).</param>
public sealed record FletNativeTierArtifact(string TranslationUnit, IReadOnlyDictionary<string, string> SupportFiles)
    : FletTierArtifact;

/// <summary>
/// A compiler for a tier above the virtual machine: bytecode in, a loadable artifact out. The C# compiler stands
/// behind it today (<see cref="FletTierCompilers"/>); the self-hosted compiler fills it once it can type a function
/// and emit IL or C. Nothing in counting, swapping, loading or unloading depends on which compiler it is.
/// </summary>
/// <remarks>Called on a thread-pool thread, never on the virtual machine's; it must not touch the running module.</remarks>
public interface IFletTierCompiler
{
    /// <summary>The tier its artifacts run on: <see cref="FletTier.Il"/> or <see cref="FletTier.Native"/>.</summary>
    FletTier Tier { get; }

    /// <summary>The artifact for <paramref name="request"/>, or null with the reason the function stays on the VM.</summary>
    FletTierArtifact? TryCompile(FletTierRequest request, out string? failure);
}
