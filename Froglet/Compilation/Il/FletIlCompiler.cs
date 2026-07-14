using System.Runtime.CompilerServices;
using Froglet.Bytecode;

namespace Froglet.Compilation.Il;

/// <summary>Compiles eligible typed Froglet functions to dynamic .NET IL.</summary>
public sealed class FletIlCompiler(BytecodeModule module)
{
    private readonly BytecodeModule _module = module ?? throw new ArgumentNullException(nameof(module));

    public FletIlCompilationResult CompileFunction(string functionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
        {
            return FletIlCompilationResult.Unsupported(
                "Dynamic IL generation is unavailable on this platform. Use the VM or the future AOT backend.");
        }

        FletFunction[] matches = _module.Functions
            .Where(function => string.Equals(function.Name, functionName, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length == 0)
            return FletIlCompilationResult.Unsupported($"Froglet function '{functionName}' was not found.");
        if (matches.Length > 1)
            return FletIlCompilationResult.Unsupported($"Froglet function name '{functionName}' is ambiguous.");

        TypedBytecodeLowerer lowerer = new(_module);
        if (!lowerer.TryLower(matches[0], out TypedFunction? typedFunction, out string? failureReason))
            return FletIlCompilationResult.Unsupported(failureReason!);

        FletIlCompiledFunction function = new DynamicMethodEmitter(_module).Emit(typedFunction!);
        return FletIlCompilationResult.Success(function);
    }
}
