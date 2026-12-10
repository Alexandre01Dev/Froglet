using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;

namespace Froglet.Compilation.Il;

/// <summary>Compiles eligible typed Froglet functions to dynamic .NET IL.</summary>
public sealed class FletIlCompiler
{
    private readonly BytecodeModule _module;
    private readonly FletLoweredModule _loweredModule;
    private readonly FletHost? _host;
    private readonly FletIlCompilationOptions _options;

    public FletIlCompiler(
        BytecodeModule module,
        FletHost? host = null,
        FletIlCompilationOptions? options = null)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _loweredModule = FletLoweredModule.Create(_module);
        _host = host;
        _options = options ?? FletIlCompilationOptions.Default;
        _options.Validate();
    }

    public FletIlCompilationResult CompileFunction(string functionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
            return FletIlCompilationResult.Unsupported(DynamicCodeUnavailable());

        FletFunction[] matches = _module.Functions
            .Where(function => string.Equals(function.Name, functionName, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length == 0)
        {
            return FletIlCompilationResult.Unsupported(new FletIlFallbackReason(
                FletIlFallbackCode.RootFunctionNotFound,
                $"Froglet function '{functionName}' was not found.",
                functionName));
        }
        if (matches.Length > 1)
        {
            return FletIlCompilationResult.Unsupported(new FletIlFallbackReason(
                FletIlFallbackCode.RootFunctionAmbiguous,
                $"Froglet function name '{functionName}' is ambiguous.",
                functionName));
        }

        int rootFunctionId = Array.IndexOf(_module.Functions.ToArray(), matches[0]);
        if (RequiresCapturedEnvironment(matches[0]) is { } rootCaptureFailure)
            return FletIlCompilationResult.Unsupported(rootCaptureFailure);
        HashSet<int> reachableFunctions = _loweredModule.CollectReachableFunctionIds(rootFunctionId);
        return Guarded(() => CompileRefinedFirst(types =>
        {
            Dictionary<int, TypedFunction>? Lower(IReadOnlySet<int>? addressLoads, out FletIlFallbackReason? failure)
            {
                failure = null;
                TypedBytecodeLowerer lowerer = new(_loweredModule, _host, types: types, addressLoads: addressLoads,
                    forIl: true);
                Dictionary<int, TypedFunction> typedFunctions = [];
                foreach (int functionId in reachableFunctions)
                {
                    FletFunction candidate = _module.Functions[functionId];
                    if (!lowerer.TryLower(candidate, out TypedFunction? typedFunction, out FletIlFallbackReason? reason))
                    {
                        failure = functionId == rootFunctionId ? reason! : WrapCalleeFailure(candidate, reason!);
                        return null;
                    }
                    typedFunctions.Add(functionId, typedFunction!);
                }
                return typedFunctions;
            }

            if (Lower(null, out FletIlFallbackReason? loweringFailure) is not { } lowered)
                return FletIlCompilationResult.Unsupported(loweringFailure!);
            lowered = RefineValueStructs(types, lowered, addressLoads => Lower(addressLoads, out _));
            FletIlCompiledFunction function = new DynamicMethodEmitter(_module, _host, _options, types)
                .Emit(lowered, rootFunctionId);
            return FletIlCompilationResult.Success(function);
        }, result => result.IsSuccess));
    }

    /// <summary>
    /// Lowers again with the structs the analysis proves safe held as .NET value types; keeps the first
    /// lowering — structs as objects — when there are none or when the second lowering does not succeed.
    /// </summary>
    private Dictionary<int, TypedFunction> RefineValueStructs(
        IlGeneratedTypes? types,
        Dictionary<int, TypedFunction> lowered,
        Func<IReadOnlySet<int>, Dictionary<int, TypedFunction>?> lowerAgain)
    {
        if (types is null)
            return lowered;
        IlStructAnalysis.Result analysis = IlStructAnalysis.Analyze(_module, lowered);
        if (analysis.Structs.Count == 0)
            return lowered;
        types.EnableValueStructs(analysis.Structs);
        if (lowerAgain(analysis.AddressLoads) is { } valueStructs)
            return valueStructs;
        types.DisableValueStructs();
        return lowered;
    }

    /// <summary>
    /// Why the last refined compilation on this thread was abandoned for the unrefined one, or null when it was
    /// not. Diagnostics only: the unrefined compilation is the one the IL tier always had, so abandoning the
    /// refinement costs speed, never correctness.
    /// </summary>
    [ThreadStatic]
    internal static string? LastRefinementFailure;

    /// <summary>How many lowerings the last compilation on this thread ran: one, or two when it fell back to the unrefined one.</summary>
    [ThreadStatic]
    internal static int LastCompilationPasses;

    /// <summary>
    /// Compiles with the generated types first — records as structs, values typed by their contracts — and,
    /// should any function not lower that way or the emission fail, compiles again exactly as the IL tier
    /// always has. A refinement can therefore make a module faster but never make it fall back to the VM. A
    /// refusal the unrefined lowering would repeat (<see cref="IsRefusedInEveryMode"/>) is returned at once.
    /// </summary>
    private TResult CompileRefinedFirst<TResult>(Func<IlGeneratedTypes?, TResult> compile, Func<TResult, bool> succeeded)
    {
        LastRefinementFailure = null;
        LastCompilationPasses = 1;
        try
        {
            TResult refined = compile(IlGeneratedTypes.Create(_module));
            if (succeeded(refined))
                return refined;
            FletIlFallbackReason? reason = refined switch
            {
                FletIlModuleCompilationResult module => module.Reason,
                FletIlCompilationResult function => function.Reason,
                _ => null
            };
            if (reason is not null && IsRefusedInEveryMode(reason.Code))
                return refined;
            LastRefinementFailure = reason?.ToString() ?? "refined lowering failed";
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or
                                              TypeLoadException or ArgumentException or BadImageFormatException)
        {
            LastRefinementFailure = exception.ToString();
        }
        ReportAbandonedRefinement(LastRefinementFailure);
        LastCompilationPasses = 2;
        return compile(null);
    }

    /// <summary>
    /// Whether the unrefined lowering refuses <paramref name="code"/> exactly as the refined one does, so that
    /// compiling again without the generated types would only repeat the refusal: an opcode or constant the IL
    /// tier never lowers, a worker spawned or awaited, a function too large to infer, a jump out of its body, a root that is
    /// missing or ambiguous. None depends on the nominal types; a refusal that may (a conversion, a type the
    /// inference could not settle, a closure found through the receiver's class) still goes through the unrefined
    /// lowering.
    /// </summary>
    internal static bool IsRefusedInEveryMode(FletIlFallbackCode code) => code is
        FletIlFallbackCode.RootFunctionNotFound or FletIlFallbackCode.RootFunctionAmbiguous or
        FletIlFallbackCode.UnsupportedOpcode or FletIlFallbackCode.UnsupportedConstantKind or
        FletIlFallbackCode.AsyncUnsupported or
        FletIlFallbackCode.FunctionTooLarge or FletIlFallbackCode.InvalidJumpTarget;

    /// <summary>
    /// With <c>FROGLET_IL_TRACE</c> set, says on stderr why the refined compilation was abandoned. Abandoning it keeps
    /// the program correct but puts every typed field and method access back on the dynamic path, which can cost
    /// the IL tier most of its speed over the virtual machine, so it must not pass unnoticed.
    /// </summary>
    private static void ReportAbandonedRefinement(string? reason)
    {
        if (reason is not null && Environment.GetEnvironmentVariable("FROGLET_IL_TRACE") is { Length: > 0 })
            Console.Error.WriteLine($"froglet il: refined compilation abandoned, every function compiled uniform: {reason}");
    }

    public FletIlCompilationResult CompileModuleInitializer()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
            return FletIlCompilationResult.Unsupported(DynamicCodeUnavailable());

        FletFunction initializer = new(
            "$module",
            0,
            Array.Empty<FletParameterInfo>(),
            0,
            Froglet.Runtime.FletTypeFacts.Void);
        return Guarded(() => CompileRefinedFirst(types =>
        {
            HashSet<int> reachableFunctions = _loweredModule.CollectReachableFunctionIds(initializer);
            if (LowerWithInitializer(initializer, reachableFunctions, types, null, out FletIlFallbackReason? failure)
                is not { } lowered)
            {
                return FletIlCompilationResult.Unsupported(failure!);
            }
            lowered = RefineValueStructs(types, lowered,
                addressLoads => LowerWithInitializer(initializer, reachableFunctions, types, addressLoads, out _));
            FletIlCompiledFunction function = new DynamicMethodEmitter(_module, _host, _options, types)
                .Emit(lowered, -1);
            return FletIlCompilationResult.Success(function);
        }, result => result.IsSuccess));
    }

    /// <summary>
    /// Compiles the module initializer and all declared event handlers into one shared IL artifact.
    /// Globals and runtime-created objects therefore retain their state across callbacks.
    /// </summary>
    public FletIlModuleCompilationResult CompileModule() => CompileModule(entryFunction: null);

    /// <summary>
    /// The module as <see cref="CompileModule()"/> compiles it, plus <paramref name="entryFunction"/> and every function
    /// it reaches, so <see cref="FletIlCompiledModule.InvokeFunction"/> can start the program on it after the
    /// top-level code — the entry function a host or <c>frog run --entry</c> names. Null compiles none.
    /// </summary>
    public FletIlModuleCompilationResult CompileModule(string? entryFunction)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
            return FletIlModuleCompilationResult.Unsupported(DynamicCodeUnavailable());

        int entryFunctionId = -1;
        if (entryFunction is not null)
        {
            entryFunctionId = _module.Functions.ToList().FindIndex(function => function.Name == entryFunction);
            if (entryFunctionId < 0)
            {
                return FletIlModuleCompilationResult.Unsupported(new FletIlFallbackReason(
                    FletIlFallbackCode.InvalidMetadataReference,
                    $"Function '{entryFunction}' was not found.",
                    Construct: entryFunction));
            }
        }

        FletFunction initializer = new(
            "$module",
            0,
            Array.Empty<FletParameterInfo>(),
            0,
            Froglet.Runtime.FletTypeFacts.Void);
        try
        {
            return CompileRefinedFirst(types => CompileModule(initializer, types, entryFunctionId),
                result => result.IsSuccess);
        }
        catch (IlEmissionUnsupportedException exception)
        {
            return FletIlModuleCompilationResult.Unsupported(TooLarge(exception));
        }
    }

    private FletIlModuleCompilationResult CompileModule(FletFunction initializer, IlGeneratedTypes? types,
        int entryFunctionId)
    {
        HashSet<int> reachableFunctions = _loweredModule.CollectReachableFunctionIds(initializer);
        if (entryFunctionId >= 0)
        {
            if (RequiresCapturedEnvironment(_module.Functions[entryFunctionId]) is { } entryFailure)
                return FletIlModuleCompilationResult.Unsupported(entryFailure);
            reachableFunctions.UnionWith(_loweredModule.CollectReachableFunctionIds(entryFunctionId));
        }
        Dictionary<string, List<int>> eventFunctionIds = new(StringComparer.Ordinal);
        foreach (FletLoweredEventGroup eventGroup in _loweredModule.EventGroups)
        {
            List<int> functionIds = [];
            eventFunctionIds.Add(eventGroup.EventName, functionIds);
            foreach (FletEventHandler eventHandler in eventGroup.Handlers)
            {
                if ((uint)eventHandler.FunctionId >= (uint)_module.Functions.Count)
                {
                    return FletIlModuleCompilationResult.Unsupported(new FletIlFallbackReason(
                        FletIlFallbackCode.InvalidEventBinding,
                        $"Event '{eventHandler.EventName}' references an invalid function id.",
                        Construct: eventHandler.EventName));
                }

                if (RequiresCapturedEnvironment(_module.Functions[eventHandler.FunctionId]) is { } handlerFailure)
                    return FletIlModuleCompilationResult.Unsupported(handlerFailure);
                functionIds.Add(eventHandler.FunctionId);
                reachableFunctions.UnionWith(
                    _loweredModule.CollectReachableFunctionIds(eventHandler.FunctionId));
            }
        }
        HashSet<int> hostFunctionIds = AddHostExportFunctions(reachableFunctions);
        foreach (int hostFunctionId in hostFunctionIds)
        {
            if (RequiresCapturedEnvironment(_module.Functions[hostFunctionId]) is { } hostFailure)
                return FletIlModuleCompilationResult.Unsupported(hostFailure);
        }

        if (LowerWithInitializer(initializer, reachableFunctions, types, null, out FletIlFallbackReason? failure)
            is not { } lowered)
        {
            return FletIlModuleCompilationResult.Unsupported(failure!);
        }
        lowered = RefineValueStructs(types, lowered,
            addressLoads => LowerWithInitializer(initializer, reachableFunctions, types, addressLoads, out _));
        FletIlCompiledModule module = new DynamicMethodEmitter(_module, _host, _options, types)
            .EmitModule(lowered, -1, eventFunctionIds, hostFunctionIds);
        return FletIlModuleCompilationResult.Success(module);
    }

    /// <summary>
    /// Lowers the module initializer, then every reachable function against the global types it settled.
    /// Null, with the reason, when any of them does not lower.
    /// </summary>
    private Dictionary<int, TypedFunction>? LowerWithInitializer(
        FletFunction initializer,
        HashSet<int> reachableFunctions,
        IlGeneratedTypes? types,
        IReadOnlySet<int>? addressLoads,
        out FletIlFallbackReason? failure)
    {
        failure = null;
        TypedBytecodeLowerer initializerLowerer = new(_loweredModule, _host, types: types, addressLoads: addressLoads,
            forIl: true);
        if (!initializerLowerer.TryLower(initializer, out TypedFunction? typedInitializer, out failure))
            return null;

        Dictionary<int, TypedFunction> typedFunctions = new() { [-1] = typedInitializer! };
        TypedBytecodeLowerer functionLowerer = new(
            _loweredModule, _host, typedInitializer!.GlobalTypes, types: types, addressLoads: addressLoads, forIl: true);
        foreach (int functionId in reachableFunctions)
        {
            FletFunction candidate = _module.Functions[functionId];
            if (!functionLowerer.TryLower(candidate, out TypedFunction? typedFunction, out FletIlFallbackReason? reason))
            {
                failure = WrapCalleeFailure(candidate, reason!);
                return null;
            }
            typedFunctions.Add(functionId, typedFunction!);
        }
        return typedFunctions;
    }

    /// <summary>
    /// An entry point is called from outside with its arguments alone, so it has no environment to receive.
    /// A function that captures is only ever reached through a function value, which carries its cells, and
    /// cannot be exposed as an entry point.
    /// </summary>
    private static FletIlFallbackReason? RequiresCapturedEnvironment(FletFunction function) =>
        function.Captures.Count == 0
            ? null
            : new FletIlFallbackReason(
                FletIlFallbackCode.ClosureUnsupported,
                $"Function '{function.Name}' captures {function.Captures.Count} cell(s) and can only be " +
                "entered through a function value, so it cannot be an IL entry point.",
                function.Name);

    private static FletIlCompilationResult Guarded(Func<FletIlCompilationResult> compile)
    {
        try
        {
            return compile();
        }
        catch (IlEmissionUnsupportedException exception)
        {
            return FletIlCompilationResult.Unsupported(TooLarge(exception));
        }
    }

    // What the emitter refused (a frame too large): a reason to stay on the virtual machine, not an error.
    private static FletIlFallbackReason TooLarge(IlEmissionUnsupportedException exception) =>
        new(FletIlFallbackCode.FunctionTooLarge, exception.Message);

    private static FletIlFallbackReason DynamicCodeUnavailable() => new(
        FletIlFallbackCode.DynamicCodeUnavailable,
        "Dynamic IL generation is unavailable on this platform. Use the VM or the future AOT backend.");

    /// <summary>
    /// Preserves the root-cause code and location of a callee failure while recording which
    /// reachable function made the whole compilation fall back.
    /// </summary>
    private static FletIlFallbackReason WrapCalleeFailure(FletFunction callee, FletIlFallbackReason reason) =>
        reason with
        {
            Message = $"Called function '{callee.Name}' is not IL-compatible: {reason.Message}"
        };

    /// <summary>
    /// Adds every method of an exported class, and what it reaches, to <paramref name="reachableFunctions"/>,
    /// and returns those methods' function ids. One incremental walk extends the set from all of them in
    /// declaration order: a program that exports thousands of methods is no longer walked once per method.
    /// </summary>
    private HashSet<int> AddHostExportFunctions(HashSet<int> reachableFunctions)
    {
        HashSet<int> hostFunctionIds = [];
        List<int> hostRoots = [];
        HashSet<string> exportedObjectTypes = _module.ExportedGlobals
            .Select(global => global.TypeName)
            .Where(typeName => typeName is not null)
            .Cast<string>()
            .ToHashSet(StringComparer.Ordinal);
        foreach (FletClass definition in _module.Classes)
        {
            if (!definition.IsExported && !exportedObjectTypes.Contains(definition.Name))
                continue;

            foreach (FletMethod method in definition.Methods.Concat(definition.StaticMethods))
            {
                if (method.IsAbstract || method.FunctionId < 0)
                    continue;
                hostFunctionIds.Add(method.FunctionId);
                hostRoots.Add(method.FunctionId);
            }
        }

        _loweredModule.AddReachableFunctionIds(reachableFunctions, hostRoots);
        return hostFunctionIds;
    }
}
