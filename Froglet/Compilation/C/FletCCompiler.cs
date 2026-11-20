using System.Reflection;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;

namespace Froglet.Compilation.C;

/// <summary>The C source for a function and the functions it calls, or why none could be emitted.</summary>
public sealed record FletCCompilationResult(string? Source, string? EntryPointName, FletCFallbackReason? FailureReason)
{
    /// <summary>Whether C was emitted.</summary>
    public bool IsSuccess => Source is not null;

    internal static FletCCompilationResult Success(string source, string entryPointName) =>
        new(source, entryPointName, null);

    internal static FletCCompilationResult Unsupported(FletCFallbackReason reason) => new(null, null, reason);
}

/// <summary>
/// Emits C from a Froglet module: the native backend's front door, mirroring <see cref="FletIlCompiler"/>.
/// </summary>
/// <remarks>
/// <para>
/// This is the step that makes the native port real rather than planned, and it is deliberately the smallest
/// version of it that runs end to end. It emits the scalar subset — numbers, booleans, arithmetic,
/// comparisons, branches, calls — which is enough for a Froglet function to become a native binary that
/// produces the same answer as the interpreter, and no more. Records, enums, lists and strings arrive with the
/// reference-counted heap partition, which is where the native port's actual gain lives.
/// </para>
/// <para>
/// Why that order: the measured floor on .NET for a two-field record is 104 bytes against C#'s 32, and the
/// whole argument for a native backend is that the same record costs 24 bytes with a reference count and no
/// object header. But a memory model written before anything compiles and runs is a memory model nobody has
/// executed. A walking skeleton first, then the part that pays.
/// </para>
/// <para>
/// A function is emitted whole or not at all, and a caller whose callee cannot be emitted is refused too: a
/// function split between native code and the interpreter would require both to agree on the representation
/// of every live value at the boundary, which is a larger problem than either backend.
/// </para>
/// </remarks>
public sealed class FletCCompiler
{
    private readonly BytecodeModule _module;
    private readonly FletLoweredModule _loweredModule;
    private readonly FletHost? _host;

    /// <param name="module">The compiled module to emit from.</param>
    /// <param name="host">The host, for the type facts the lowering needs.</param>
    public FletCCompiler(BytecodeModule module, FletHost? host = null)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _loweredModule = FletLoweredModule.Create(_module);
        _host = host;
    }

    /// <summary>
    /// The native runtime header, read from the assembly so the emitted C and the shipped
    /// <c>froglet-rt.h</c> cannot drift apart.
    /// </summary>
    public static string RuntimeHeaderSource { get; } = ReadRuntimeHeader();

    /// <summary>Emits a translation unit for one function and everything it calls.</summary>
    public FletCCompilationResult CompileFunction(string functionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);

        int rootFunctionId = -1;
        for (int index = 0; index < _module.Functions.Count; index++)
        {
            if (!string.Equals(_module.Functions[index].Name, functionName, StringComparison.Ordinal))
                continue;
            if (rootFunctionId >= 0)
            {
                return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                    "FLETC1506", $"Froglet function name '{functionName}' is ambiguous."));
            }
            rootFunctionId = index;
        }

        if (rootFunctionId < 0)
        {
            return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                "FLETC1507", $"Froglet function '{functionName}' was not found."));
        }

        HashSet<int> reachable = _loweredModule.CollectReachableFunctionIds(rootFunctionId);
        TypedBytecodeLowerer lowerer = new(_loweredModule, _host);
        Dictionary<int, TypedFunction> typedFunctions = [];
        foreach (int functionId in reachable)
        {
            if (!lowerer.TryLower(_module.Functions[functionId], out TypedFunction? typed,
                    out FletIlFallbackReason? reason))
            {
                return FletCCompilationResult.Unsupported(
                    FletCFallbackReason.LoweringRefused(reason!.ToString()));
            }
            typedFunctions.Add(functionId, typed!);
        }

        // Names are resolved before any body is emitted, so a call can be written without knowing yet
        // whether the callee's body will emit; if one fails, the whole unit is refused anyway.
        Dictionary<int, string> names = typedFunctions.ToDictionary(
            entry => entry.Key,
            entry => CTypeNames.FunctionName(entry.Value.Function.Name, entry.Key));

        List<string> signatures = [];
        List<string> definitions = [];
        foreach ((int functionId, TypedFunction typed) in typedFunctions.OrderBy(entry => entry.Key))
        {
            CFunctionEmitter emitter = new(
                _module, typed, functionId,
                callee => names.TryGetValue(callee, out string? name) ? name : null);
            if (!emitter.TryEmitSignature(out string? signature, out FletCFallbackReason? signatureReason))
                return FletCCompilationResult.Unsupported(signatureReason!);
            if (!emitter.TryEmit(out string? definition, out FletCFallbackReason? bodyReason))
                return FletCCompilationResult.Unsupported(bodyReason!);

            signatures.Add(signature!);
            definitions.Add(definition!);
        }

        StringBuilder source = new();
        source.AppendLine("/* Generated by the Froglet C backend. Do not edit. */")
            .AppendLine("#include \"froglet-rt.h\"")
            .AppendLine();
        foreach (string signature in signatures)
            source.Append(signature).AppendLine(";");
        source.AppendLine();
        foreach (string definition in definitions)
            source.AppendLine(definition);

        return FletCCompilationResult.Success(source.ToString(), names[rootFunctionId]);
    }

    private static string ReadRuntimeHeader()
    {
        using Stream stream = typeof(FletCCompiler).Assembly
            .GetManifestResourceStream("Froglet.Native.froglet-rt.h")
            ?? throw new InvalidOperationException(
                "froglet-rt.h is missing from the Froglet assembly; the C backend cannot emit without it.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
