using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Tiering;

/// <summary>
/// The IL tier: the function and everything it calls compiled by <see cref="FletIlCompiler.CompileFunction(string)"/>
/// into a collectible (<c>RunAndCollect</c>) dynamic assembly of its own, with the Safe budget instrumentation.
/// </summary>
/// <remarks>
/// Unloading is dropping the reference: the assembly's lease (<c>IlDynamicOperations.IlContextLease</c>) is held by
/// the generated type alone, so once the tier's slot and this object are gone the collector reclaims the code.
/// </remarks>
internal static class FletIlTier
{
    /// <summary>The Safe budget's ceiling; each call runs under what is left of the virtual machine's budget.</summary>
    private const long CompiledBudgetCeiling = long.MaxValue / 4;

    public static bool IsAvailable => RuntimeFeature.IsDynamicCodeSupported && RuntimeFeature.IsDynamicCodeCompiled;

    public static FletTierCode? TryCompile(
        BytecodeModule module, FletHost host, FletTierCandidate candidate, out string? failure)
    {
        failure = null;
        if (!candidate.AllowsIl)
        {
            failure = candidate.Reason ?? "The IL tier does not take this function.";
            return null;
        }
        if (!IsAvailable)
        {
            failure = "Dynamic IL is not available in this process.";
            return null;
        }

        FletIlCompilationResult compiled = new FletIlCompiler(module, host, new FletIlCompilationOptions
        {
            BudgetMode = FletIlBudgetMode.Safe,
            InstructionBudget = CompiledBudgetCeiling
        }).CompileFunction(candidate.Name);
        if (!compiled.IsSuccess || compiled.Function is null)
        {
            failure = compiled.FailureReason?.ToString() ?? "The IL compiler declined the function.";
            return null;
        }
        return new IlCode(candidate, compiled.Function);
    }

    /// <summary>The compiled function behind IL tier code, or null for other code: for the unloading tests.</summary>
    internal static FletIlCompiledFunction? CompiledFunctionOf(FletTierCode? code) => (code as IlCode)?.Function;

    private sealed class IlCode(FletTierCandidate candidate, FletIlCompiledFunction function) : FletTierCode(candidate)
    {
        private FletIlCompiledFunction? _function = function;

        public override FletTier Tier => FletTier.Il;

        /// <summary>The compiled function, for a test that checks the assembly goes once the code is dropped.</summary>
        internal FletIlCompiledFunction? Function => _function;

        public override bool TryInvoke(
            ReadOnlySpan<FletValue> arguments, long instructionsLeft, out FletValue result, out long instructionsSpent)
        {
            result = FletValue.Null;
            instructionsSpent = 0;
            FletIlCompiledFunction? compiled = _function;
            if (compiled is null || instructionsLeft <= 0)
                return false;

            FletValue[] converted = new FletValue[arguments.Length];
            for (int index = 0; index < arguments.Length; index++)
            {
                if (!FletTierValues.TryNormalize(arguments[index], Candidate.Parameters[index], out converted[index]))
                    return false;
            }

            try
            {
                compiled.Budget?.SetActiveLimit(Math.Min(instructionsLeft, compiled.Budget.Limit));
                object? returned = compiled.InvokeFletValues(converted);
                instructionsSpent = compiled.ExecutedInstructionCount;
                result = Candidate.Return == FletTierValueKind.Void || returned is null
                    ? FletValue.Null
                    : IlNativeCallOperations.ToFletValue(returned);
                return true;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A runtime error, the budget or the stack: the function changed nothing, so the virtual machine
                // runs the call again and reports its own error.
                return false;
            }
        }

        public override void Dispose() => _function = null;
    }
}

/// <summary>How the values of a pure scalar function cross between tiers.</summary>
internal static class FletTierValues
{
    /// <summary>
    /// The argument as the compiled code takes it: exactly the declared kind. Anything else — an Int the virtual
    /// machine let through where a Float is declared, say — is not converted, because the virtual machine would go on
    /// computing with what it was given: the call stays there, and so do its results.
    /// </summary>
    public static bool TryNormalize(FletValue value, FletTierValueKind kind, out FletValue normalized)
    {
        normalized = value;
        return kind switch
        {
            FletTierValueKind.Int => value.Kind == FletValueKind.Integer,
            FletTierValueKind.Float => value.Kind == FletValueKind.Float,
            FletTierValueKind.Bool => value.Kind == FletValueKind.Bool,
            FletTierValueKind.String => value.Kind == FletValueKind.String,
            _ => false
        };
    }
}
