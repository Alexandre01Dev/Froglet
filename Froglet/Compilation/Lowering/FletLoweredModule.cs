using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Lowering;

/// <summary>One module function with its resolved, exclusive instruction extent.</summary>
public sealed record FletLoweredFunction(int FunctionId, FletFunction Function, int EndPoint)
{
    public int EntryPoint => Function.EntryPoint;
}

/// <summary>All handlers of one event contract, preserved in source declaration order.</summary>
public sealed record FletLoweredEventGroup(string EventName, IReadOnlyList<FletEventHandler> Handlers);

/// <summary>
/// The explicit, backend-neutral lowered view of one bytecode module. It resolves each function's
/// instruction extent, groups event handlers deterministically in declaration order, and computes
/// conservative call reachability, so the VM, the dynamic IL backend, and the future AOT backend
/// consume one deterministic model instead of re-deriving these facts independently.
/// Creating the model never mutates the module and two creations over the same module are equal.
/// </summary>
public sealed class FletLoweredModule
{
    private readonly int[] _sortedEntryPoints;
    private readonly Dictionary<string, FletLoweredEventGroup> _eventGroupsByName;
    // Built on first use: the reachability walks ask for them at every dynamic call site and every root.
    private Dictionary<(string Name, int ParameterCount), int[]>? _objectMethodCandidates;
    private int[]? _objectHookFunctionIds;

    private FletLoweredModule(
        BytecodeModule module,
        FletLoweredFunction[] functions,
        int[] sortedEntryPoints,
        FletLoweredEventGroup[] eventGroups)
    {
        Module = module;
        Functions = functions;
        _sortedEntryPoints = sortedEntryPoints;
        EventGroups = eventGroups;
        _eventGroupsByName = eventGroups.ToDictionary(group => group.EventName, StringComparer.Ordinal);
    }

    public BytecodeModule Module { get; }

    /// <summary>Every module function with its extent, indexed by function id.</summary>
    public IReadOnlyList<FletLoweredFunction> Functions { get; }

    /// <summary>Event handler groups in first-declaration order; handlers keep source order.</summary>
    public IReadOnlyList<FletLoweredEventGroup> EventGroups { get; }

    public static FletLoweredModule Create(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        int[] sortedEntryPoints = module.Functions
            .Select(function => function.EntryPoint)
            .Order()
            .ToArray();

        FletLoweredFunction[] functions = new FletLoweredFunction[module.Functions.Count];
        for (int functionId = 0; functionId < module.Functions.Count; functionId++)
        {
            FletFunction function = module.Functions[functionId];
            functions[functionId] = new FletLoweredFunction(
                functionId,
                function,
                FindExtentEnd(sortedEntryPoints, module.Instructions.Count, function.EntryPoint));
        }

        List<FletLoweredEventGroup> eventGroups = [];
        Dictionary<string, List<FletEventHandler>> handlersByEvent = new(StringComparer.Ordinal);
        foreach (FletEventHandler handler in module.EventHandlers)
        {
            if (!handlersByEvent.TryGetValue(handler.EventName, out List<FletEventHandler>? handlers))
            {
                handlers = [];
                handlersByEvent.Add(handler.EventName, handlers);
                eventGroups.Add(new FletLoweredEventGroup(handler.EventName, handlers));
            }
            handlers.Add(handler);
        }

        return new FletLoweredModule(module, functions, sortedEntryPoints, eventGroups.ToArray());
    }

    public FletLoweredFunction GetFunction(int functionId) => Functions[functionId];

    public bool TryGetEventGroup(string eventName, out FletLoweredEventGroup? group) =>
        _eventGroupsByName.TryGetValue(eventName, out group);

    /// <summary>
    /// The exclusive end of the instruction extent starting at <paramref name="entryPoint"/>:
    /// the smallest function entry point strictly greater than it, or the instruction count.
    /// Also valid for synthetic roots (such as the module initializer) that own the leading
    /// instructions without appearing in the function table.
    /// </summary>
    public int GetExtentEnd(int entryPoint) =>
        FindExtentEnd(_sortedEntryPoints, Module.Instructions.Count, entryPoint);

    /// <summary>
    /// Collects every function conservatively reachable from a root function, including dynamic
    /// object-method dispatch candidates matched by name and arity and every class's declared
    /// `equals`/`hashCode`/`toString` value hooks.
    /// </summary>
    public HashSet<int> CollectReachableFunctionIds(int rootFunctionId)
    {
        HashSet<int> reachable = [];
        Stack<int> pending = new();
        pending.Push(rootFunctionId);
        AddObjectHooks(pending);
        DrainReachable(reachable, pending);
        return reachable;
    }

    /// <summary>
    /// Collects every function conservatively reachable from an external root (such as the module
    /// initializer) whose instructions live in the module but which has no function id.
    /// </summary>
    public HashSet<int> CollectReachableFunctionIds(FletFunction externalRoot)
    {
        ArgumentNullException.ThrowIfNull(externalRoot);
        HashSet<int> reachable = [];
        Stack<int> pending = new();
        AddCalls(externalRoot.EntryPoint, GetExtentEnd(externalRoot.EntryPoint), pending);
        AddObjectHooks(pending);
        DrainReachable(reachable, pending);
        return reachable;
    }

    /// <summary>
    /// Adds to <paramref name="reachable"/> every function reachable from each root in turn, as
    /// <c>reachable.UnionWith(CollectReachableFunctionIds(root))</c> would for each root in order: the same
    /// functions, added in the same order. <paramref name="reachable"/> must be empty or closed under
    /// reachability (a union of sets returned by <see cref="CollectReachableFunctionIds(int)"/> and its
    /// overload): a function already in it is not walked again, so each function is walked at most once over
    /// all the roots instead of once per root that reaches it.
    /// </summary>
    public void AddReachableFunctionIds(HashSet<int> reachable, IEnumerable<int> rootFunctionIds)
    {
        ArgumentNullException.ThrowIfNull(reachable);
        ArgumentNullException.ThrowIfNull(rootFunctionIds);
        Stack<int> pending = new();
        foreach (int rootFunctionId in rootFunctionIds)
        {
            pending.Push(rootFunctionId);
            AddObjectHooks(pending);
            DrainReachable(reachable, pending);
        }
    }

    private void DrainReachable(HashSet<int> reachable, Stack<int> pending)
    {
        while (pending.Count > 0)
        {
            int functionId = pending.Pop();
            if (!reachable.Add(functionId))
                continue;
            FletLoweredFunction function = Functions[functionId];
            AddCalls(function.EntryPoint, function.EndPoint, pending);
        }
    }

    private void AddCalls(int entryPoint, int endPoint, Stack<int> pending)
    {
        for (int index = entryPoint; index < endPoint; index++)
        {
            Instruction instruction = Module.Instructions[index];
            // MakeClosure reaches a function without calling it: the value it builds can be called later,
            // so the target has to be compiled like any other callee.
            if (instruction.OpCode is OpCode.CallFlet or OpCode.MakeClosure &&
                (uint)instruction.Operand < (uint)Module.Functions.Count)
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
        foreach (int functionId in LazyInitializer.EnsureInitialized(ref _objectHookFunctionIds, CollectObjectHooks))
            pending.Push(functionId);
    }

    /// <summary>
    /// Every class's declared <c>equals</c>/<c>hashCode</c>/<c>toString</c> value hook, in class order then
    /// method order.
    /// </summary>
    private int[] CollectObjectHooks()
    {
        List<int> functionIds = [];
        foreach (FletClass classDefinition in Module.Classes)
        {
            foreach (FletMethod method in classDefinition.Methods)
            {
                if (method.Name is "equals" or "hashCode" or "toString" && method.FunctionId >= 0)
                    functionIds.Add(method.FunctionId);
            }
        }
        return functionIds.ToArray();
    }

    private void AddObjectMethodCandidates(Instruction instruction, Stack<int> pending)
    {
        if ((uint)instruction.Operand >= (uint)Module.Constants.Count ||
            Module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return;
        }

        string methodName = Module.Constants[instruction.Operand].AsString();
        Dictionary<(string Name, int ParameterCount), int[]> candidates =
            LazyInitializer.EnsureInitialized(ref _objectMethodCandidates, IndexObjectMethodCandidates);
        if (!candidates.TryGetValue((methodName, instruction.Operand2), out int[]? functionIds))
            return;
        foreach (int functionId in functionIds)
            pending.Push(functionId);
    }

    /// <summary>
    /// The instance methods of every class by dispatch name and arity, each list in class order then method
    /// order (a function id shared by several classes appears once per class), so that a dynamic call site
    /// finds its candidates without scanning every method of every class.
    /// </summary>
    private Dictionary<(string Name, int ParameterCount), int[]> IndexObjectMethodCandidates()
    {
        Dictionary<(string Name, int ParameterCount), List<int>> candidates = [];
        foreach (FletClass classDefinition in Module.Classes)
        {
            foreach (FletMethod method in classDefinition.Methods)
            {
                if (method.FunctionId < 0)
                    continue;
                if (!candidates.TryGetValue((method.Name, method.ParameterCount), out List<int>? functionIds))
                {
                    functionIds = [];
                    candidates.Add((method.Name, method.ParameterCount), functionIds);
                }
                functionIds.Add(method.FunctionId);
            }
        }
        return candidates.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private static int FindExtentEnd(int[] sortedEntryPoints, int instructionCount, int entryPoint)
    {
        int low = 0;
        int high = sortedEntryPoints.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (sortedEntryPoints[middle] <= entryPoint)
                low = middle + 1;
            else
                high = middle;
        }
        return low < sortedEntryPoints.Length ? sortedEntryPoints[low] : instructionCount;
    }
}
