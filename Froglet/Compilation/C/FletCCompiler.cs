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
    public static string RuntimeHeaderSource { get; } = ReadEmbedded("Froglet.Native.froglet-rt.h");

    /// <summary>
    /// The native runtime's translation unit. Nearly all of the runtime is <c>static inline</c> in the
    /// header, because a retain should not be a function call; this holds what must exist exactly once.
    /// </summary>
    public static string RuntimeSource { get; } = ReadEmbedded("Froglet.Native.froglet-rt.c");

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
        HashSet<int> usedRecords = [];
        Dictionary<string, CValueModel.ListElement> usedLists = new(StringComparer.Ordinal);
        CValueModel.CheckRegistry checks = new(_module, recordId => usedRecords.Add(recordId));
        foreach ((int functionId, TypedFunction typed) in typedFunctions.OrderBy(entry => entry.Key))
        {
            // Records carried across labels as join variables are found optimistically: assume every
            // candidate qualifies, emit, drop the pairs some path contradicted, and emit again until none
            // is. Each round only removes pairs, so it ends, and a function rarely needs more than two.
            HashSet<(int Label, int Local)> carried = CFunctionEmitter.CarriedCandidates(_module, typed);
            CFunctionEmitter emitter;
            string? definition;
            while (true)
            {
                emitter = new CFunctionEmitter(
                    _module, typed, functionId,
                    callee => names.TryGetValue(callee, out string? name) ? name : null,
                    callee => typedFunctions.TryGetValue(callee, out TypedFunction? target)
                        ? target.ParameterTypes
                        : null,
                    checks.TryRegister,
                    carried,
                    callee => typedFunctions.TryGetValue(callee, out TypedFunction? target)
                        ? target.ReturnType
                        : null,
                    rootFunctionId);
                if (!emitter.TryEmit(out definition, out FletCFallbackReason? bodyReason))
                    return FletCCompilationResult.Unsupported(bodyReason!);
                if (emitter.CarriedFailures.Count == 0)
                    break;
                carried.ExceptWith(emitter.CarriedFailures);
            }

            if (!emitter.TryEmitSignature(out string? signature, out FletCFallbackReason? signatureReason))
                return FletCCompilationResult.Unsupported(signatureReason!);

            signatures.Add(signature!);
            definitions.Add(definition!);
            usedRecords.UnionWith(emitter.UsedRecords);
            foreach ((string name, CValueModel.ListElement element) in emitter.UsedLists)
                usedLists[name] = element;
        }

        // Every function has emitted by now, so the set of records the unit mentions is complete — but a
        // record typed by another one brings that one in, so the closure is taken before anything renders.
        CValueModel.ExpandRecordClosure(_module, usedRecords);
        if (!CValueModel.TryEmitRecordTables(_module, usedRecords, out string? tables,
                out FletCFallbackReason? tableReason))
            return FletCCompilationResult.Unsupported(tableReason!);

        StringBuilder source = new();
        source.AppendLine("/* Generated by the Froglet C backend. Do not edit. */")
            .AppendLine("#include \"froglet-rt.h\"")
            .AppendLine();
        if (tables!.Length > 0)
            source.Append(tables);
        source.Append(checks.Render());

        // List element definitions come after the record tables: a list of records names its record's
        // definition and sizes its elements by the record's value struct.
        foreach (CValueModel.ListElement element in usedLists.Values.OrderBy(element => element.DefinitionName, StringComparer.Ordinal))
            source.AppendLine(CValueModel.RenderListDefinition(_module, element));
        if (usedLists.Count > 0)
            source.AppendLine();
        foreach (string signature in signatures)
            source.Append(signature).AppendLine(";");
        source.AppendLine();
        foreach (string definition in definitions)
            source.AppendLine(definition);

        return FletCCompilationResult.Success(source.ToString(), names[rootFunctionId]);
    }

    private static string ReadEmbedded(string resourceName)
    {
        using Stream stream = typeof(FletCCompiler).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"'{resourceName}' is missing from the Froglet assembly; the C backend cannot emit without it.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
