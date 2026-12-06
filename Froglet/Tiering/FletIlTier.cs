using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Tiering;

/// <summary>
/// The IL tier's loader: runs a <see cref="FletIlTierArtifact"/> whatever compiler made it. Unloading is dropping the
/// reference: the artifact's assembly is collectible, so once the slot and this code are gone the collector
/// reclaims it.
/// </summary>
internal static class FletIlTier
{
    public static bool IsAvailable => RuntimeFeature.IsDynamicCodeSupported && RuntimeFeature.IsDynamicCodeCompiled;

    public static FletTierCode? TryLoad(FletIlTierArtifact artifact, FletTierCandidate candidate, out string? failure)
    {
        failure = null;
        MethodInfo entry = artifact.Entry;
        if (!entry.IsStatic)
        {
            failure = $"The IL entry '{entry.Name}' is not static.";
            return null;
        }
        if (entry.DeclaringType?.Assembly.IsCollectible != true)
        {
            failure = $"The IL entry '{entry.Name}' is not in a collectible assembly, so it could never be unloaded.";
            return null;
        }
        ParameterInfo[] parameters = entry.GetParameters();
        if (parameters.Length != candidate.Parameters.Count ||
            parameters.Where((parameter, index) => parameter.ParameterType != ClrType(candidate.Parameters[index])).Any() ||
            entry.ReturnType != ClrType(candidate.Return))
        {
            failure = $"The IL entry '{entry.Name}' does not have the signature of '{candidate.Name}'.";
            return null;
        }
        return new IlCode(candidate, artifact);
    }

    /// <summary>The entry method behind IL tier code, or null for other code: for the unloading tests.</summary>
    internal static MethodInfo? EntryOf(FletTierCode? code) => (code as IlCode)?.Artifact?.Entry;

    internal static Type ClrType(FletTierValueKind kind) => kind switch
    {
        FletTierValueKind.Int => typeof(long),
        FletTierValueKind.Float => typeof(double),
        FletTierValueKind.Bool => typeof(bool),
        FletTierValueKind.String => typeof(string),
        _ => typeof(void)
    };

    private sealed class IlCode(FletTierCandidate candidate, FletIlTierArtifact artifact) : FletTierCode(candidate)
    {
        public FletIlTierArtifact? Artifact { get; private set; } = artifact;

        public override FletTier Tier => FletTier.Il;

        public override bool TryInvoke(
            ReadOnlySpan<FletValue> arguments, long instructionsLeft, out FletValue result, out long instructionsSpent)
        {
            result = FletValue.Null;
            instructionsSpent = 0;
            FletIlTierArtifact? loaded = Artifact;
            if (loaded is null || instructionsLeft <= 0)
                return false;

            object?[] converted = new object?[arguments.Length];
            for (int index = 0; index < arguments.Length; index++)
            {
                FletValue argument = arguments[index];
                if (!FletTierValues.TryNormalize(argument, Candidate.Parameters[index], out argument))
                    return false;
                converted[index] = Candidate.Parameters[index] switch
                {
                    FletTierValueKind.Int => argument.AsInteger(),
                    FletTierValueKind.Float => argument.AsFloat(),
                    FletTierValueKind.Bool => argument.AsBoolean(),
                    _ => argument.AsString()
                };
            }

            try
            {
                loaded.SetFuel?.Invoke(instructionsLeft);
                object? returned = loaded.Entry.Invoke(null, converted);
                instructionsSpent = loaded.FuelSpent?.Invoke() ?? 0;
                result = returned switch
                {
                    null => FletValue.Null,
                    long integer => FletValue.FromInteger(integer),
                    double number => FletValue.FromFloat(number),
                    bool truth => FletValue.FromBoolean(truth),
                    string text => FletValue.FromString(text),
                    _ => throw new InvalidOperationException("The IL entry returned a value of another kind.")
                };
                return true;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A runtime error, the budget or the stack: the function changed nothing, so the virtual machine
                // runs the call again and reports its own error.
                return false;
            }
        }

        public override void Dispose() => Artifact = null;
    }
}

/// <summary>
/// The C# compiler standing behind the IL tier (the bootstrap, until the self-hosted compiler emits IL):
/// <see cref="FletIlCompiler.CompileFunction(string)"/> compiles the function and everything it calls into a
/// <c>RunAndCollect</c> dynamic assembly of its own, metered with the Safe budget.
/// </summary>
internal sealed class FletCSharpIlTierCompiler : IFletTierCompiler
{
    /// <summary>The Safe budget's ceiling; each call runs under what is left of the virtual machine's budget.</summary>
    private const long CompiledBudgetCeiling = long.MaxValue / 4;

    public FletTier Tier => FletTier.Il;

    public FletTierArtifact? TryCompile(FletTierRequest request, out string? failure)
    {
        failure = null;
        if (!FletIlTier.IsAvailable)
        {
            failure = "Dynamic IL is not available in this process.";
            return null;
        }

        FletIlCompilationResult compiled = new FletIlCompiler(request.Module, request.Host, new FletIlCompilationOptions
        {
            BudgetMode = FletIlBudgetMode.Safe,
            InstructionBudget = CompiledBudgetCeiling
        }).CompileFunction(request.Candidate.Name);
        if (!compiled.IsSuccess || compiled.Function is not { } function)
        {
            failure = compiled.FailureReason?.ToString() ?? "The IL compiler declined the function.";
            return null;
        }

        // The entry method itself, through a delegate of its own signature (the compiled function does not hand its
        // method out): the budget's entry wrapper when the code is metered, which starts each call's count anew.
        Type[] signature = [.. function.ParameterTypes, function.ReturnType];
        Type delegateType = Expression.GetDelegateType(signature);
        Delegate entry = (Delegate)typeof(FletIlCompiledFunction)
            .GetMethod(nameof(FletIlCompiledFunction.CreateDelegate))!
            .MakeGenericMethod(delegateType)
            .Invoke(function, null)!;
        FletIlInstructionBudget? budget = function.Budget;
        return new FletIlTierArtifact(
            entry.Method,
            budget is null ? null : left => budget.SetActiveLimit(Math.Min(left, budget.Limit)),
            budget is null ? null : () => budget.ExecutedInstructions);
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
