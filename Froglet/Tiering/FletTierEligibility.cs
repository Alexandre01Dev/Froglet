using Froglet.Bytecode;
using Froglet.Compilation.Lowering;
using Froglet.Runtime;

namespace Froglet.Tiering;

/// <summary>A value that crosses between the virtual machine and compiled code in tiered loading's first version.</summary>
public enum FletTierValueKind
{
    /// <summary>An <c>Int</c>: a 64-bit integer.</summary>
    Int,

    /// <summary>A <c>Float</c>: a 64-bit IEEE double.</summary>
    Float,

    /// <summary>A <c>Bool</c>.</summary>
    Bool,

    /// <summary>A <c>String</c>, immutable on every tier (the IL tier only).</summary>
    String,

    /// <summary>No value: a return type only.</summary>
    Void
}

/// <summary>Whether, and how, one function may leave the virtual machine.</summary>
/// <param name="FunctionId">The function's id in its module.</param>
/// <param name="Name">The function's Froglet name.</param>
/// <param name="Parameters">How each argument crosses, or empty when the function is not eligible.</param>
/// <param name="Return">How the result crosses.</param>
/// <param name="AllowsIl">Whether the IL tier may run it.</param>
/// <param name="AllowsNative">Whether the native tier may run it.</param>
/// <param name="Reason">Why it stays on the virtual machine (or why the native tier is refused), else null.</param>
public sealed record FletTierCandidate(
    int FunctionId,
    string Name,
    IReadOnlyList<FletTierValueKind> Parameters,
    FletTierValueKind Return,
    bool AllowsIl,
    bool AllowsNative,
    string? Reason)
{
    /// <summary>
    /// Whether the function's call graph is recursive: the reason the native tier refuses it under a .NET host, and
    /// what a native tier with a stack guard (FletVm's, <see cref="FletModuleTier"/>) accepts.
    /// </summary>
    public bool IsRecursive { get; init; }

    /// <summary>
    /// Whether a native tier that guards the C stack may run the function: it is pure and scalar, uses no String,
    /// and may be recursive (<see cref="FletModuleTier"/>).
    /// </summary>
    public bool AllowsGuardedNative { get; init; }
}

/// <summary>
/// Which functions tiered loading may swap (Docs/froglet/tiered-loading.md, "What blocks the swap"). Version 1 swaps
/// <b>pure scalar functions</b> only: their parameters and result are Int, Float or Bool (String too on the IL tier),
/// and their body — and the body of every function they call — reads and writes nothing but its own locals: no
/// globals, no objects, collections, closures, natives, externs, futures, try or throw.
/// </summary>
/// <remarks>
/// <para>
/// Purity is what makes the swap safe without deoptimisation: compiled code that fails in any way — a runtime error,
/// the budget, the stack — has changed nothing the program can see, so the call simply runs again on the virtual
/// machine, which reports its own error with its own span. Results are therefore the virtual machine's by
/// construction whenever compiled code does not succeed, and the tests check they are the same when it does.
/// </para>
/// <para>
/// The native tier also refuses a function whose call graph is recursive: native frames live on the C stack, and a
/// recursion the virtual machine would carry in its growing frame array could overflow it, which ends the process.
/// The IL tier's budget instrumentation checks the stack at each entry, so recursion stays allowed there.
/// </para>
/// </remarks>
public static class FletTierEligibility
{
    /// <summary>The instructions a pure scalar body may contain (CallFlet is checked against its callee).</summary>
    private static readonly HashSet<OpCode> PureOpCodes =
    [
        OpCode.LoadConstant, OpCode.LoadLocal, OpCode.StoreLocal, OpCode.CheckType, OpCode.CastType,
        OpCode.CopyValue, OpCode.Duplicate, OpCode.Pop,
        OpCode.Add, OpCode.Subtract, OpCode.Multiply, OpCode.Divide, OpCode.Remainder, OpCode.Negate,
        OpCode.Not, OpCode.ToBoolean,
        OpCode.Equal, OpCode.NotEqual, OpCode.Less, OpCode.LessOrEqual, OpCode.Greater, OpCode.GreaterOrEqual,
        OpCode.Jump, OpCode.JumpIfFalse, OpCode.CallFlet, OpCode.Return
    ];

    /// <summary>Analyses every function of <paramref name="module"/>, by function id.</summary>
    public static IReadOnlyList<FletTierCandidate> Analyze(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        FletLoweredModule lowered = FletLoweredModule.Create(module);
        int count = module.Functions.Count;

        // First the bodies on their own, then the closure over calls: a body is pure when it and every callee are.
        string?[] bodyFailure = new string?[count];
        bool[] usesString = new bool[count];
        List<int>[] callees = new List<int>[count];
        for (int id = 0; id < count; id++)
            bodyFailure[id] = CheckBody(module, lowered, id, out usesString[id], out callees[id]);

        FletTierCandidate[] candidates = new FletTierCandidate[count];
        for (int id = 0; id < count; id++)
            candidates[id] = Analyze(module, id, bodyFailure, usesString, callees);
        return candidates;
    }

    private static FletTierCandidate Analyze(
        BytecodeModule module, int id, string?[] bodyFailure, bool[] usesString, List<int>[] callees)
    {
        FletFunction function = module.Functions[id];
        FletTierCandidate Refuse(string reason) =>
            new(id, function.Name, [], FletTierValueKind.Void, false, false, reason);

        if (function.Name.StartsWith('$') || function.Name.Contains('.', StringComparison.Ordinal))
            return Refuse("Only top-level functions are swapped in version 1 (not methods, lambdas or glue).");
        if (function.Captures.Count != 0 || function.CapturedLocals.Count != 0)
            return Refuse("The function captures or shares cells with a closure.");

        List<FletTierValueKind> parameters = [];
        foreach (FletParameterInfo parameter in function.Parameters)
        {
            if (parameter.IsReference)
                return Refuse($"Parameter '{parameter.Name}' is a ref.");
            if (ToKind(parameter.TypeName, parameter.RuntimeTypeName) is not { } kind || kind == FletTierValueKind.Void)
                return Refuse($"Parameter '{parameter.Name}' is not Int, Float, Bool or String.");
            parameters.Add(kind);
        }
        FletTierValueKind? returns = function.ReturnTypeName is null
            ? null
            : ToKind(function.ReturnTypeName, function.RuntimeReturnTypeName);
        if (returns is null)
            return Refuse("The return type is not Int, Float, Bool, String or Void.");

        // The bodies this function reaches, and whether the call graph among them has a cycle.
        HashSet<int> reachable = [];
        Stack<int> pending = new([id]);
        while (pending.Count > 0)
        {
            int next = pending.Pop();
            if (!reachable.Add(next))
                continue;
            if (bodyFailure[next] is { } failure)
            {
                return Refuse(next == id
                    ? failure
                    : $"It calls '{module.Functions[next].Name}', which is not pure: {failure}");
            }
            foreach (int callee in callees[next])
                pending.Push(callee);
        }

        string? nativeRefusal = null;
        bool recursive = HasCycle(reachable, callees);
        bool strings = parameters.Contains(FletTierValueKind.String) || returns == FletTierValueKind.String ||
            reachable.Any(callee => usesString[callee]);
        if (strings)
        {
            nativeRefusal = "Strings do not cross the native tier's ABI in version 1.";
        }
        else if (recursive)
        {
            nativeRefusal = "The call graph is recursive, and native frames live on the C stack.";
        }

        return new FletTierCandidate(id, function.Name, parameters, returns.Value, true, nativeRefusal is null,
            nativeRefusal) { IsRecursive = recursive, AllowsGuardedNative = !strings };
    }

    /// <summary>Why one body is not pure, or null; also its callees and whether it touches a String.</summary>
    private static string? CheckBody(
        BytecodeModule module, FletLoweredModule lowered, int id, out bool usesString, out List<int> callees)
    {
        usesString = false;
        callees = [];
        FletLoweredFunction extent = lowered.Functions[id];
        if (extent.EntryPoint < 0 || extent.EndPoint > module.Instructions.Count || extent.EntryPoint >= extent.EndPoint)
            return "Its instructions could not be located.";
        if (module.Functions[id].Captures.Count != 0 || module.Functions[id].CapturedLocals.Count != 0)
            return "It captures or shares cells with a closure.";

        for (int index = extent.EntryPoint; index < extent.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (!PureOpCodes.Contains(instruction.OpCode))
                return $"It uses {instruction.OpCode}, which reaches state outside its own locals.";
            switch (instruction.OpCode)
            {
                case OpCode.CallFlet:
                    if ((uint)instruction.Operand >= (uint)module.Functions.Count)
                        return "It calls an unknown function.";
                    callees.Add(instruction.Operand);
                    break;
                case OpCode.LoadConstant:
                    if ((uint)instruction.Operand >= (uint)module.Constants.Count)
                        return "It loads an unknown constant.";
                    FletValueKind kind = module.Constants[instruction.Operand].Kind;
                    if (kind == FletValueKind.String)
                        usesString = true;
                    else if (kind is not (FletValueKind.Null or FletValueKind.Bool or FletValueKind.Integer
                             or FletValueKind.Float))
                        return $"It loads a {kind} constant.";
                    break;
            }
        }
        return null;
    }

    /// <summary>
    /// The instructions that reach what the virtual machine shares with the rest of the program, which a native tier
    /// owning its heap (<see cref="FletModuleTier"/>) refuses: globals, the display, externs, futures, the end of the
    /// program. The host's functions are judged one by one (<see cref="PureNativeModules"/>).
    /// </summary>
    private static readonly HashSet<OpCode> SharedStateOpCodes =
    [
        OpCode.LoadGlobal, OpCode.StoreGlobal, OpCode.CreateGlobalReference, OpCode.FreshGlobalCell,
        OpCode.AppendChildren, OpCode.CallExtern, OpCode.Halt,
        OpCode.CreateFuture, OpCode.CompleteFuture, OpCode.CompletedFuture, OpCode.FutureThen
    ];

    /// <summary>
    /// The host modules whose functions give the same answer for the same arguments and change nothing else: what a
    /// native tier may call in place of the host, since the C backend has its own.
    /// </summary>
    private static readonly string[] PureNativeModules = ["std.math."];

    /// <summary>
    /// The standard library's pure globals (StandardFletModule.cs): conversions, bounds, ranges, UTF-8, type names and
    /// the failures (assert, panic) that the machine reports again. Not print, the clock or the processor count.
    /// </summary>
    private static readonly HashSet<string> PureNativeFunctions = new(StringComparer.Ordinal)
    {
        "std.Float", "std.Int", "std.String", "std.str", "std.assert", "std.panic", "std.clamp", "std.min", "std.max",
        "std.len", "std.range", "std.toUtf8", "std.fromUtf8", "std.typeOf"
    };

    /// <summary>
    /// How a function's arguments and result cross a native tier that takes scalars only: Int, Float or Bool each
    /// (Void too for the result); null when a parameter is a ref or another type, or the function captures from
    /// outside. Locals its own closures capture stay inside the call.
    /// </summary>
    public static (IReadOnlyList<FletTierValueKind> Parameters, FletTierValueKind Return)? ScalarSignature(
        FletFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        if (function.Captures.Count != 0)
            return null;
        List<FletTierValueKind> parameters = [];
        foreach (FletParameterInfo parameter in function.Parameters)
        {
            if (parameter.IsReference ||
                ToKind(parameter.TypeName, parameter.RuntimeTypeName) is not { } kind ||
                kind is FletTierValueKind.Void or FletTierValueKind.String)
            {
                return null;
            }
            parameters.Add(kind);
        }
        if (function.ReturnTypeName is null ||
            ToKind(function.ReturnTypeName, function.RuntimeReturnTypeName) is not { } returns ||
            returns == FletTierValueKind.String)
        {
            return null;
        }
        return (parameters, returns);
    }

    /// <summary>
    /// Why a native tier that owns its heap may not run the bodies <paramref name="functions"/> (a root and all it
    /// reaches), or null when it may: they read and write no global, call no host function but the pure ones
    /// (<paramref name="nativeName"/> names a native function id "module.name"), start no future and draw nothing.
    /// Objects, collections, strings, closures and errors made inside are the tier's own: with scalar arguments and a
    /// scalar result, nothing they hold is seen by the machine, and a run that fails is run again by the machine.
    /// </summary>
    public static string? SharedStateUse(BytecodeModule module, IEnumerable<int> functions, Func<int, string?> nativeName)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(functions);
        ArgumentNullException.ThrowIfNull(nativeName);
        FletLoweredModule lowered = FletLoweredModule.Create(module);
        foreach (int id in functions)
        {
            if ((uint)id >= (uint)module.Functions.Count)
                return "It reaches an unknown function.";
            FletLoweredFunction extent = lowered.Functions[id];
            string name = module.Functions[id].Name;
            if (extent.EntryPoint < 0 || extent.EndPoint > module.Instructions.Count || extent.EntryPoint >= extent.EndPoint)
                return $"The instructions of '{name}' could not be located.";
            for (int index = extent.EntryPoint; index < extent.EndPoint; index++)
            {
                Instruction instruction = module.Instructions[index];
                if (SharedStateOpCodes.Contains(instruction.OpCode))
                    return $"'{name}' uses {instruction.OpCode}, which reaches state the machine shares.";
                if (instruction.OpCode == OpCode.CallNative && nativeName(instruction.Operand) is var native &&
                    !IsPureNative(native))
                {
                    return $"'{name}' calls the host's '{native ?? "?"}', which is not known to be pure.";
                }
            }
        }
        return null;
    }

    private static bool IsPureNative(string? qualifiedName) =>
        qualifiedName is not null && (PureNativeFunctions.Contains(qualifiedName) ||
            PureNativeModules.Any(prefix => qualifiedName.StartsWith(prefix, StringComparison.Ordinal)));

    private static bool HasCycle(HashSet<int> nodes, List<int>[] callees)
    {
        // Iterative depth-first search with three colours: 1 on the path, 2 finished.
        Dictionary<int, int> colour = [];
        foreach (int start in nodes)
        {
            if (colour.ContainsKey(start))
                continue;
            Stack<(int Node, int Next)> path = new();
            path.Push((start, 0));
            colour[start] = 1;
            while (path.Count > 0)
            {
                (int node, int next) = path.Pop();
                if (next < callees[node].Count)
                {
                    path.Push((node, next + 1));
                    int callee = callees[node][next];
                    if (colour.TryGetValue(callee, out int state))
                    {
                        if (state == 1)
                            return true;
                        continue;
                    }
                    colour[callee] = 1;
                    path.Push((callee, 0));
                }
                else
                {
                    colour[node] = 2;
                }
            }
        }
        return false;
    }

    private static FletTierValueKind? ToKind(string? typeName, string? runtimeTypeName)
    {
        if (runtimeTypeName is not null && !string.Equals(runtimeTypeName, typeName, StringComparison.Ordinal))
            return null;
        return typeName switch
        {
            FletTypeFacts.Int => FletTierValueKind.Int,
            FletTypeFacts.Float => FletTierValueKind.Float,
            FletTypeFacts.Bool => FletTierValueKind.Bool,
            FletTypeFacts.String => FletTierValueKind.String,
            FletTypeFacts.Void => FletTierValueKind.Void,
            _ => null
        };
    }
}
