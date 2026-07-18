using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Hosting;

namespace Froglet.Compilation.Il;

/// <summary>Compiles eligible typed Froglet functions to dynamic .NET IL.</summary>
public sealed class FletIlCompiler
{
    private readonly BytecodeModule _module;
    private readonly FletHost? _host;
    private readonly FletIlCompilationOptions _options;

    public FletIlCompiler(
        BytecodeModule module,
        FletHost? host = null,
        FletIlCompilationOptions? options = null)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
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
        HashSet<int> reachableFunctions = CollectReachableFunctions(rootFunctionId);
        TypedBytecodeLowerer lowerer = new(_module, _host);
        Dictionary<int, TypedFunction> typedFunctions = [];
        foreach (int functionId in reachableFunctions)
        {
            FletFunction candidate = _module.Functions[functionId];
            if (!lowerer.TryLower(candidate, out TypedFunction? typedFunction, out FletIlFallbackReason? reason))
            {
                return FletIlCompilationResult.Unsupported(
                    functionId == rootFunctionId ? reason! : WrapCalleeFailure(candidate, reason!));
            }
            typedFunctions.Add(functionId, typedFunction!);
        }

        FletIlCompiledFunction function = new DynamicMethodEmitter(_module, _host, _options)
            .Emit(typedFunctions, rootFunctionId);
        return FletIlCompilationResult.Success(function);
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
        TypedBytecodeLowerer initializerLowerer = new(_module, _host);
        if (!initializerLowerer.TryLower(
                initializer,
                out TypedFunction? typedInitializer,
                out FletIlFallbackReason? initializerFailure))
        {
            return FletIlCompilationResult.Unsupported(initializerFailure!);
        }

        HashSet<int> reachableFunctions = CollectReachableFunctions(initializer);
        Dictionary<int, TypedFunction> typedFunctions =
            new() { [-1] = typedInitializer! };
        TypedBytecodeLowerer functionLowerer = new(_module, _host, typedInitializer!.GlobalTypes);
        foreach (int functionId in reachableFunctions)
        {
            FletFunction candidate = _module.Functions[functionId];
            if (!functionLowerer.TryLower(
                    candidate,
                    out TypedFunction? typedFunction,
                    out FletIlFallbackReason? reason))
            {
                return FletIlCompilationResult.Unsupported(WrapCalleeFailure(candidate, reason!));
            }
            typedFunctions.Add(functionId, typedFunction!);
        }

        FletIlCompiledFunction function = new DynamicMethodEmitter(_module, _host, _options)
            .Emit(typedFunctions, -1);
        return FletIlCompilationResult.Success(function);
    }

    /// <summary>
    /// Compiles the module initializer and all declared event handlers into one shared IL artifact.
    /// Globals and runtime-created objects therefore retain their state across callbacks.
    /// </summary>
    public FletIlModuleCompilationResult CompileModule()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
            return FletIlModuleCompilationResult.Unsupported(DynamicCodeUnavailable());

        FletFunction initializer = new(
            "$module",
            0,
            Array.Empty<FletParameterInfo>(),
            0,
            Froglet.Runtime.FletTypeFacts.Void);
        TypedBytecodeLowerer initializerLowerer = new(_module, _host);
        if (!initializerLowerer.TryLower(
                initializer,
                out TypedFunction? typedInitializer,
                out FletIlFallbackReason? initializerFailure))
        {
            return FletIlModuleCompilationResult.Unsupported(initializerFailure!);
        }

        HashSet<int> reachableFunctions = CollectReachableFunctions(initializer);
        Dictionary<string, List<int>> eventFunctionIds = new(StringComparer.Ordinal);
        foreach (FletEventHandler eventHandler in _module.EventHandlers)
        {
            if ((uint)eventHandler.FunctionId >= (uint)_module.Functions.Count)
            {
                return FletIlModuleCompilationResult.Unsupported(new FletIlFallbackReason(
                    FletIlFallbackCode.InvalidEventBinding,
                    $"Event '{eventHandler.EventName}' references an invalid function id.",
                    Construct: eventHandler.EventName));
            }

            if (!eventFunctionIds.TryGetValue(eventHandler.EventName, out List<int>? functionIds))
            {
                functionIds = [];
                eventFunctionIds.Add(eventHandler.EventName, functionIds);
            }
            functionIds.Add(eventHandler.FunctionId);
            reachableFunctions.UnionWith(CollectReachableFunctions(eventHandler.FunctionId));
        }
        HashSet<int> hostFunctionIds = AddHostExportFunctions(reachableFunctions);

        Dictionary<int, TypedFunction> typedFunctions = new() { [-1] = typedInitializer! };
        TypedBytecodeLowerer functionLowerer = new(_module, _host, typedInitializer!.GlobalTypes);
        foreach (int functionId in reachableFunctions)
        {
            FletFunction candidate = _module.Functions[functionId];
            if (!functionLowerer.TryLower(
                    candidate,
                    out TypedFunction? typedFunction,
                    out FletIlFallbackReason? reason))
            {
                return FletIlModuleCompilationResult.Unsupported(WrapCalleeFailure(candidate, reason!));
            }

            typedFunctions.Add(functionId, typedFunction!);
        }

        FletIlCompiledModule module = new DynamicMethodEmitter(_module, _host, _options)
            .EmitModule(typedFunctions, -1, eventFunctionIds, hostFunctionIds);
        return FletIlModuleCompilationResult.Success(module);
    }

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

    private HashSet<int> AddHostExportFunctions(HashSet<int> reachableFunctions)
    {
        HashSet<int> hostFunctionIds = [];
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
                reachableFunctions.UnionWith(CollectReachableFunctions(method.FunctionId));
            }
        }

        return hostFunctionIds;
    }

    private HashSet<int> CollectReachableFunctions(int rootFunctionId)
    {
        HashSet<int> reachable = [];
        Stack<int> pending = new();
        pending.Push(rootFunctionId);
        AddObjectHooks(pending);
        while (pending.Count > 0)
        {
            int functionId = pending.Pop();
            if (!reachable.Add(functionId))
                continue;

            FletFunction function = _module.Functions[functionId];
            int endPoint = FindEndPoint(function);
            for (int index = function.EntryPoint; index < endPoint; index++)
            {
                Instruction instruction = _module.Instructions[index];
                if (instruction.OpCode == OpCode.CallFlet &&
                    (uint)instruction.Operand < (uint)_module.Functions.Count)
                {
                    pending.Push(instruction.Operand);
                }
                else if (instruction.OpCode == OpCode.CallObjectMethod)
                {
                    AddObjectMethodCandidates(instruction, pending);
                }
            }
        }
        return reachable;
    }

    private HashSet<int> CollectReachableFunctions(FletFunction root)
    {
        HashSet<int> reachable = [];
        Stack<int> pending = new();
        AddCalls(root, pending);
        AddObjectHooks(pending);
        while (pending.Count > 0)
        {
            int functionId = pending.Pop();
            if (!reachable.Add(functionId))
                continue;
            AddCalls(_module.Functions[functionId], pending);
        }
        return reachable;
    }

    private void AddCalls(FletFunction function, Stack<int> pending)
    {
        int endPoint = FindEndPoint(function);
        for (int index = function.EntryPoint; index < endPoint; index++)
        {
            Instruction instruction = _module.Instructions[index];
            if (instruction.OpCode == OpCode.CallFlet &&
                (uint)instruction.Operand < (uint)_module.Functions.Count)
            {
                pending.Push(instruction.Operand);
            }
            else if (instruction.OpCode == OpCode.CallObjectMethod)
            {
                AddObjectMethodCandidates(instruction, pending);
            }
        }
    }

    private void AddObjectHooks(Stack<int> pending)
    {
        foreach (FletClass classDefinition in _module.Classes)
        {
            foreach (FletMethod method in classDefinition.Methods.Where(method =>
                         method.Name is "equals" or "hashCode" or "toString" && method.FunctionId >= 0))
            {
                pending.Push(method.FunctionId);
            }
        }
    }

    private void AddObjectMethodCandidates(Instruction instruction, Stack<int> pending)
    {
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != Froglet.Runtime.FletValueKind.String)
        {
            return;
        }

        string methodName = _module.Constants[instruction.Operand].AsString();
        foreach (FletMethod method in _module.Classes
                     .SelectMany(classDefinition => classDefinition.Methods)
                     .Where(method => method.FunctionId >= 0 &&
                                      method.ParameterCount == instruction.Operand2 &&
                                      string.Equals(method.Name, methodName, StringComparison.Ordinal)))
        {
            pending.Push(method.FunctionId);
        }
    }

    private int FindEndPoint(FletFunction function)
    {
        int endPoint = _module.Instructions.Count;
        foreach (FletFunction candidate in _module.Functions)
        {
            if (candidate.EntryPoint > function.EntryPoint && candidate.EntryPoint < endPoint)
                endPoint = candidate.EntryPoint;
        }
        return endPoint;
    }
}
