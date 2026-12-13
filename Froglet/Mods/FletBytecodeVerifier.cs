using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Mods;

/// <summary>One reason a module was refused: its code, its message, and the instruction it is about (or -1).</summary>
public sealed record FletVerificationError(string Code, string Message, int Instruction = -1)
{
    public override string ToString() => Instruction >= 0 ? $"{Code} at instruction {Instruction}: {Message}" : $"{Code}: {Message}";
}

/// <summary>A module the verifier refused, with every reason found (at most <see cref="FletBytecodeVerifier.MaximumErrors"/>).</summary>
public sealed class FletVerificationException(IReadOnlyList<FletVerificationError> errors)
    : Exception("The bytecode was refused: " + string.Join("; ", errors))
{
    public IReadOnlyList<FletVerificationError> Errors { get; } = errors;
}

/// <summary>
/// Checks a module that came from a file nobody vouches for (a mod) before anything runs it: that it is code the
/// Froglet compiler could have produced, and that it reaches only the native modules the game allows
/// (FROGLET_SPEC.md §15.9.3).
/// </summary>
/// <remarks>
/// <para>
/// Tables (FLET6010): every id within its table and equal to its position; entry points increasing, inside the
/// code, with room for their locals; every method, constructor and event handler naming a function that exists,
/// with the same number of parameters; only the constants the compiler emits; no <c>extern</c>.
/// </para>
/// <para>
/// Code (FLET6011), for the module initializer and for each function separately: every operand within the table
/// it names (constants, globals, locals, upvalues, functions, classes, enums, records and their fields), type and
/// member names that are strings, counts that are not negative; every jump and catch target inside the same
/// function; the stack height the same on every path into an instruction and never below the function's own
/// operands (a function cannot read or overwrite its caller's frame); no path running off the end of a function;
/// <c>Halt</c> only at the end of the initializer, <c>Return</c> only in a function; no <c>CallExtern</c>.
/// </para>
/// <para>
/// Imports (FLET6012): each native function called belongs to a module the game allows, and no module that
/// declares a capability (network, files, processes, environment, ffi) is ever allowed: a mod has no ambient
/// authority, it reaches the world only through the game's API.
/// </para>
/// <para>
/// What it leaves to run time: the kinds of values. The virtual machine checks each one where it is used (a
/// wrong one is a Froglet error, never a crash), and the typed backends lower only code whose types they can
/// infer, falling back to the virtual machine otherwise.
/// </para>
/// </remarks>
public static class FletBytecodeVerifier
{
    public const string TableCode = "FLET6010";
    public const string CodeCode = "FLET6011";
    public const string ImportCode = "FLET6012";

    /// <summary>The verifier stops after this many errors.</summary>
    public const int MaximumErrors = 32;

    /// <summary>The most stack slots one function may use above its locals.</summary>
    public const int MaximumStackDepth = 1 << 16;

    /// <summary>The most locals one function may have.</summary>
    public const int MaximumLocals = 1 << 16;

    /// <summary>
    /// Verifies <paramref name="module"/> against <paramref name="host"/>, whose native functions its calls name.
    /// <paramref name="allowedModules"/> lists the native modules the code may call; null allows every module of
    /// the host that declares no capability. <paramref name="grantedCapabilities"/> names the capabilities the code was
    /// given (a plugin's <c>caps</c>, std.plugins): a module that declares one of them is allowed; null gives none, as for
    /// a mod.
    /// </summary>
    public static IReadOnlyList<FletVerificationError> Verify(
        BytecodeModule module, FletHost host, IReadOnlyCollection<string>? allowedModules = null,
        IReadOnlyCollection<string>? grantedCapabilities = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(host);
        Verifier verifier = new(module, host, allowedModules, grantedCapabilities);
        verifier.Run();
        return verifier.Errors;
    }

    /// <summary>Like <see cref="Verify"/>, throwing a <see cref="FletVerificationException"/> when anything is wrong.</summary>
    public static void EnsureValid(BytecodeModule module, FletHost host, IReadOnlyCollection<string>? allowedModules = null)
    {
        IReadOnlyList<FletVerificationError> errors = Verify(module, host, allowedModules);
        if (errors.Count > 0)
            throw new FletVerificationException(errors);
    }

    private sealed class Verifier(
        BytecodeModule module, FletHost host, IReadOnlyCollection<string>? allowedModules,
        IReadOnlyCollection<string>? grantedCapabilities)
    {
        public List<FletVerificationError> Errors { get; } = [];

        private bool Full => Errors.Count >= MaximumErrors;

        private readonly HashSet<string> _refusedImports = new(StringComparer.Ordinal);

        private void Table(string message)
        {
            if (!Full)
                Errors.Add(new FletVerificationError(TableCode, message));
        }

        private void Code(int instruction, string message)
        {
            if (!Full)
                Errors.Add(new FletVerificationError(CodeCode, message, instruction));
        }

        public void Run()
        {
            CheckTables();
            if (Errors.Count > 0)
                return; // The code checks index the tables: they must hold first.
            int[] starts = new int[module.Functions.Count + 1];
            int[] ends = new int[module.Functions.Count + 1];
            int initializerEnd = module.Functions.Count > 0 ? module.Functions[0].EntryPoint : module.Instructions.Count;
            starts[0] = 0;
            ends[0] = initializerEnd;
            for (int function = 0; function < module.Functions.Count; function++)
            {
                starts[function + 1] = module.Functions[function].EntryPoint;
                ends[function + 1] = function + 1 < module.Functions.Count
                    ? module.Functions[function + 1].EntryPoint
                    : module.Instructions.Count;
            }
            for (int region = 0; region < starts.Length && !Full; region++)
                CheckRegion(region - 1, starts[region], ends[region]);
        }

        private void CheckTables()
        {
            if (module.Externs.Count > 0)
                Table("the module declares extern functions: a mod may not call native libraries.");
            if (module.Instructions.Count == 0)
                Table("the module has no code.");
            int globals = module.GlobalNames.Count;
            int previousEntry = 0;
            for (int id = 0; id < module.Functions.Count; id++)
            {
                FletFunction function = module.Functions[id];
                if (function.EntryPoint <= previousEntry || function.EntryPoint >= module.Instructions.Count)
                {
                    Table($"function {id} ('{function.Name}') starts at {function.EntryPoint}: entry points increase " +
                          "with the function id, after the initializer, inside the code.");
                }
                previousEntry = function.EntryPoint;
                if (function.LocalCount < function.ParameterCount || function.LocalCount > MaximumLocals)
                    Table($"function {id} has {function.LocalCount} locals for {function.ParameterCount} parameters.");
                foreach (int slot in function.CapturedLocals)
                {
                    if ((uint)slot >= (uint)function.LocalCount)
                        Table($"function {id} captures local {slot} of {function.LocalCount}.");
                }
                foreach (FletCapture capture in function.Captures)
                {
                    if (capture.Slot < 0 || capture.Source == FletCaptureSource.Global && capture.Slot >= globals)
                        Table($"function {id} captures {capture.Source} {capture.Slot}.");
                }
                if (function.CaptureTypeNames is { } captureTypes && captureTypes.Count != function.Captures.Count)
                    Table($"function {id} types {captureTypes.Count} captures of {function.Captures.Count}.");
            }
            foreach (FletExportedGlobal global in module.ExportedGlobals)
            {
                if ((uint)global.Slot >= (uint)globals)
                    Table($"exported global '{global.Name}' is slot {global.Slot} of {globals}.");
            }
            for (int id = 0; id < module.Classes.Count; id++)
                CheckClass(id, module.Classes[id], globals);
            for (int id = 0; id < module.Enums.Count; id++)
            {
                if (module.Enums[id].Id != id)
                    Table($"enum {id} says it is enum {module.Enums[id].Id}.");
                foreach (FletEnumVariantDefinition variant in module.Enums[id].Variants)
                {
                    if (variant.RuntimePayloadTypes is { } runtime && runtime.Count != variant.PayloadTypes.Count)
                        Table($"enum {id} variant '{variant.Name}' has payload types of two lengths.");
                }
            }
            for (int id = 0; id < module.Records.Count; id++)
            {
                if (module.Records[id].Id != id)
                    Table($"record {id} says it is record {module.Records[id].Id}.");
            }
            foreach (FletEventHandler handler in module.EventHandlers)
            {
                if ((uint)handler.FunctionId >= (uint)module.Functions.Count ||
                    module.Functions[handler.FunctionId].ParameterCount != handler.ParameterCount ||
                    module.Functions[handler.FunctionId].Captures.Count != 0)
                {
                    Table($"the handler of '{handler.EventName}' names function {handler.FunctionId} with " +
                          $"{handler.ParameterCount} parameters.");
                }
            }
            for (int index = 0; index < module.Constants.Count; index++)
            {
                if (!IsConstantKind(module.Constants[index].Kind))
                    Table($"constant {index} is a {module.Constants[index].Kind}, which the compiler never emits.");
            }
        }

        private static bool IsConstantKind(FletValueKind kind) => kind is FletValueKind.Null or FletValueKind.Bool
            or FletValueKind.Integer or FletValueKind.Float or FletValueKind.String or FletValueKind.Length
            or FletValueKind.LengthUnit;

        private void CheckClass(int id, FletClass definition, int globals)
        {
            int classes = module.Classes.Count;
            if (definition.Id != id)
                Table($"class {id} says it is class {definition.Id}.");
            if (definition.BaseClassId is { } baseId && ((uint)baseId >= (uint)classes || baseId == id))
                Table($"class {id} ('{definition.Name}') extends class {baseId}.");
            foreach (int compatible in definition.CompatibleClassIds)
            {
                if ((uint)compatible >= (uint)classes)
                    Table($"class {id} is compatible with class {compatible} of {classes}.");
            }
            foreach (FletField field in definition.Fields)
            {
                if (!IsConstantKind(field.DefaultValue.Kind))
                    Table($"field '{definition.Name}.{field.Name}' defaults to a {field.DefaultValue.Kind}.");
            }
            foreach (FletStaticField field in definition.StaticFields)
            {
                if ((uint)field.GlobalSlot >= (uint)globals)
                    Table($"static field '{definition.Name}.{field.Name}' is global {field.GlobalSlot} of {globals}.");
            }
            foreach (FletConstructor constructor in definition.Constructors.Append(definition.Constructor).OfType<FletConstructor>())
            {
                if ((uint)constructor.FunctionId >= (uint)module.Functions.Count ||
                    module.Functions[constructor.FunctionId].Captures.Count != 0)
                    Table($"a constructor of '{definition.Name}' is function {constructor.FunctionId}.");
            }
            foreach (FletMethod method in definition.Methods.Concat(definition.StaticMethods))
            {
                if (method.IsAbstract && method.FunctionId == -1)
                    continue;
                // An instance method's function takes 'this' first; the method's count leaves it out.
                int receiver = definition.Methods.Contains(method) ? 1 : 0;
                if ((uint)method.FunctionId >= (uint)module.Functions.Count ||
                    module.Functions[method.FunctionId].ParameterCount != method.ParameterCount + receiver ||
                    module.Functions[method.FunctionId].Captures.Count != 0)
                {
                    Table($"method '{definition.Name}.{method.Name}' names function {method.FunctionId} with " +
                          $"{method.ParameterCount} parameters.");
                }
            }
        }

        /// <summary>The checks of one function's code (<paramref name="functionId"/> -1: the initializer).</summary>
        private void CheckRegion(int functionId, int start, int end)
        {
            FletFunction? function = functionId >= 0 ? module.Functions[functionId] : null;
            int[] depthAt = new int[end - start];
            Array.Fill(depthAt, -1);
            Stack<int> work = new();
            Enter(start, 0, -1);

            void Enter(int target, int depth, int from)
            {
                if (target < start || target >= end)
                {
                    Code(from, $"a jump to {target}, outside its function ({start}..{end - 1}).");
                    return;
                }
                int seen = depthAt[target - start];
                if (seen < 0)
                {
                    depthAt[target - start] = depth;
                    work.Push(target);
                }
                else if (seen != depth)
                {
                    Code(target, $"the stack holds {seen} value(s) on one path here and {depth} on another.");
                }
            }

            while (work.Count > 0 && !Full)
            {
                int index = work.Pop();
                Instruction instruction = module.Instructions[index];
                int depth = depthAt[index - start];
                if (!TryCheck(instruction, index, function, start, end, out int pops, out int pushes, out Flow flow))
                    continue;
                if (pops > depth)
                {
                    Code(index, $"{instruction.OpCode} takes {pops} value(s) and the stack holds {depth}.");
                    continue;
                }
                int after = depth - pops + pushes;
                if (after > MaximumStackDepth)
                {
                    Code(index, $"the stack grows past {MaximumStackDepth} values.");
                    continue;
                }
                switch (flow)
                {
                    case Flow.Next:
                        if (index + 1 >= end)
                            Code(index, "the code runs off the end of its function.");
                        else
                            Enter(index + 1, after, index);
                        break;
                    case Flow.Jump:
                        Enter(instruction.Operand, after, index);
                        break;
                    case Flow.Branch:
                        Enter(instruction.Operand, after, index);
                        if (index + 1 >= end)
                            Code(index, "the code runs off the end of its function.");
                        else
                            Enter(index + 1, after, index);
                        break;
                    case Flow.Try:
                        // The handler starts with the stack as it was at EnterTry, plus the error caught.
                        Enter(instruction.Operand, depth + 1, index);
                        Enter(index + 1, after, index);
                        break;
                    case Flow.Stop:
                        break;
                }
            }

            // Code no path reaches (the compiler leaves some, an implicit return after an explicit one) never runs
            // on the virtual machine, but a backend may still translate it: its operands must hold all the same.
            for (int index = start; index < end && !Full; index++)
            {
                if (depthAt[index - start] >= 0)
                    continue;
                Instruction instruction = module.Instructions[index];
                if (TryCheck(instruction, index, function, start, end, out _, out _, out Flow flow) &&
                    flow is Flow.Jump or Flow.Branch or Flow.Try &&
                    (instruction.Operand < start || instruction.Operand >= end))
                {
                    Code(index, $"a jump to {instruction.Operand}, outside its function ({start}..{end - 1}).");
                }
            }
        }

        private enum Flow { Next, Jump, Branch, Try, Stop }

        private bool Constant(int index, Instruction instruction, int constant, bool mustBeString)
        {
            if ((uint)constant >= (uint)module.Constants.Count)
            {
                Code(index, $"{instruction.OpCode} names constant {constant} of {module.Constants.Count}.");
                return false;
            }
            if (mustBeString && module.Constants[constant].Kind != FletValueKind.String)
            {
                Code(index, $"{instruction.OpCode} names constant {constant}, a {module.Constants[constant].Kind}, " +
                            "where a name is expected.");
                return false;
            }
            return true;
        }

        private bool InRange(int index, Instruction instruction, int value, int count, string what)
        {
            if ((uint)value < (uint)count)
                return true;
            Code(index, $"{instruction.OpCode} names {what} {value} of {count}.");
            return false;
        }

        private bool Count(int index, Instruction instruction, int value, int maximum = MaximumStackDepth)
        {
            if (value >= 0 && value <= maximum)
                return true;
            Code(index, $"{instruction.OpCode} takes a count of {value}.");
            return false;
        }

        private bool InFunction(int index, Instruction instruction, FletFunction? function)
        {
            if (function is not null)
                return true;
            Code(index, $"{instruction.OpCode} outside a function: the initializer has no frame.");
            return false;
        }

        private bool TryCheck(
            Instruction instruction, int index, FletFunction? function, int start, int end,
            out int pops, out int pushes, out Flow flow)
        {
            pops = 0;
            pushes = 1;
            flow = Flow.Next;
            int operand = instruction.Operand;
            int operand2 = instruction.Operand2;
            int globals = module.GlobalNames.Count;
            switch (instruction.OpCode)
            {
                case OpCode.LoadConstant:
                    return Constant(index, instruction, operand, mustBeString: false);
                case OpCode.LoadGlobal:
                case OpCode.CreateGlobalReference:
                    return InRange(index, instruction, operand, globals, "global");
                case OpCode.StoreGlobal:
                    pops = 1;
                    pushes = 0;
                    return InRange(index, instruction, operand, globals, "global");
                case OpCode.LoadLocal:
                case OpCode.CreateLocalReference:
                    return InFunction(index, instruction, function) &&
                           InRange(index, instruction, operand, function!.LocalCount, "local");
                case OpCode.StoreLocal:
                    pops = 1;
                    pushes = 0;
                    return InFunction(index, instruction, function) &&
                           InRange(index, instruction, operand, function!.LocalCount, "local");
                case OpCode.CreateObjectFieldReference:
                case OpCode.GetObjectField:
                    pops = 1;
                    return Count(index, instruction, operand, int.MaxValue) &&
                           InRange(index, instruction, operand2, module.Classes.Count, "class");
                case OpCode.SetObjectField:
                case OpCode.InitializeObjectField:
                    pops = 2;
                    return Count(index, instruction, operand, int.MaxValue) &&
                           InRange(index, instruction, operand2, module.Classes.Count, "class");
                case OpCode.CreateNativePropertyReference:
                case OpCode.GetNativeProperty:
                case OpCode.CheckType:
                case OpCode.TypeIs:
                case OpCode.CastType:
                    pops = 1;
                    return Constant(index, instruction, operand, mustBeString: true);
                case OpCode.CreateIndexReference:
                case OpCode.StoreReference:
                case OpCode.Add:
                case OpCode.Subtract:
                case OpCode.Multiply:
                case OpCode.Divide:
                case OpCode.Remainder:
                case OpCode.Equal:
                case OpCode.NotEqual:
                case OpCode.Less:
                case OpCode.LessOrEqual:
                case OpCode.Greater:
                case OpCode.GreaterOrEqual:
                case OpCode.GetIndex:
                case OpCode.GetIterationCount:
                    pops = 2;
                    return true;
                case OpCode.StoreReferenceDiscard:
                case OpCode.AppendChildren:
                case OpCode.CompleteFuture:
                case OpCode.FutureThen:
                    pops = 2;
                    pushes = 0;
                    return true;
                case OpCode.LoadReference:
                case OpCode.CopyValue:
                case OpCode.Negate:
                case OpCode.Not:
                case OpCode.ToBoolean:
                case OpCode.GetIterationVersion:
                case OpCode.CheckRangeStep:
                    pops = 1;
                    return true;
                case OpCode.Duplicate:
                    pops = 1;
                    pushes = 2;
                    return true;
                case OpCode.Pop:
                    pops = 1;
                    pushes = 0;
                    return true;
                case OpCode.SetIndex:
                case OpCode.GetIterationItem:
                case OpCode.GetIterationValue:
                    pops = 3;
                    return true;
                case OpCode.SliceList:
                    pops = 4;
                    return true;
                case OpCode.CreateFuture:
                    return true;
                case OpCode.CompletedFuture:
                    pops = 1;
                    if (operand is 0 or 1)
                        return true;
                    Code(index, $"CompletedFuture with {operand}: 0 (Ok) or 1 (Err).");
                    return false;
                case OpCode.Jump:
                    pushes = 0;
                    flow = Flow.Jump;
                    return true;
                case OpCode.JumpIfFalse:
                    pops = 1;
                    pushes = 0;
                    flow = Flow.Branch;
                    return true;
                case OpCode.EnterTry:
                    pushes = 0;
                    flow = Flow.Try;
                    return Constant(index, instruction, operand2, mustBeString: true);
                case OpCode.LeaveTry:
                case OpCode.LeaveCatch:
                    pushes = 0;
                    return true;
                case OpCode.Throw:
                    pushes = 0;
                    flow = Flow.Stop;
                    if (operand is 0 or 1)
                    {
                        pops = operand == 0 ? 1 : 0;
                        return true;
                    }
                    Code(index, $"Throw with {operand}: 0 (the value) or 1 (rethrow).");
                    return false;
                case OpCode.Return:
                    pops = 1;
                    pushes = 0;
                    flow = Flow.Stop;
                    return InFunction(index, instruction, function);
                case OpCode.Halt:
                    pushes = 0;
                    flow = Flow.Stop;
                    if (function is null && index == end - 1)
                        return true;
                    Code(index, "Halt anywhere but at the end of the initializer.");
                    return false;
                case OpCode.CallFlet:
                {
                    if (!InRange(index, instruction, operand, module.Functions.Count, "function"))
                        return false;
                    FletFunction callee = module.Functions[operand];
                    if (operand2 != callee.ParameterCount || callee.Captures.Count != 0)
                    {
                        Code(index, $"CallFlet passes {operand2} argument(s) to '{callee.Name}', which takes " +
                                    $"{callee.ParameterCount}{(callee.Captures.Count != 0 ? " and is a closure" : "")}.");
                        return false;
                    }
                    pops = operand2;
                    return true;
                }
                case OpCode.CallObjectMethod:
                case OpCode.CallNativeMethod:
                    pops = operand2 + 1;
                    return Constant(index, instruction, operand, mustBeString: true) && Count(index, instruction, operand2);
                case OpCode.CallValue:
                    pops = operand2 + 1;
                    return Count(index, instruction, operand2);
                case OpCode.CallNative:
                    pops = operand2;
                    return Count(index, instruction, operand2) && Native(index, operand, operand2);
                case OpCode.CreateObject:
                {
                    if (!InRange(index, instruction, operand, module.Classes.Count, "class"))
                        return false;
                    FletClass definition = module.Classes[operand];
                    if (definition.IsAbstract || definition.IsInterface)
                    {
                        Code(index, $"CreateObject of '{definition.Name}', which is abstract or an interface.");
                        return false;
                    }
                    return true;
                }
                case OpCode.CreateError:
                    if (operand is not (1 or 2))
                    {
                        Code(index, $"CreateError from {operand} value(s): 1 or 2.");
                        return false;
                    }
                    pops = operand;
                    return true;
                case OpCode.CreateList:
                    pops = operand;
                    return Count(index, instruction, operand);
                case OpCode.CreateMap:
                    pops = operand * 2;
                    return Count(index, instruction, operand, MaximumStackDepth / 2);
                case OpCode.MakeClosure:
                    return InRange(index, instruction, operand, module.Functions.Count, "function") &&
                           ClosureCaptures(index, module.Functions[operand], function);
                case OpCode.LoadUpvalue:
                case OpCode.CreateUpvalueReference:
                    return InFunction(index, instruction, function) &&
                           InRange(index, instruction, operand, function!.Captures.Count, "upvalue");
                case OpCode.StoreUpvalue:
                    pops = 1;
                    pushes = 0;
                    return InFunction(index, instruction, function) &&
                           InRange(index, instruction, operand, function!.Captures.Count, "upvalue");
                case OpCode.FreshLocalCell:
                    pushes = 0;
                    if (!InFunction(index, instruction, function))
                        return false;
                    if (function!.CapturedLocals.Contains(operand))
                        return true;
                    Code(index, $"FreshLocalCell of local {operand}, which no closure captures.");
                    return false;
                case OpCode.FreshGlobalCell:
                    pushes = 0;
                    return InRange(index, instruction, operand, globals, "global");
                case OpCode.MakeEnum:
                    if (!InRange(index, instruction, operand, module.Enums.Count, "enum") ||
                        !InRange(index, instruction, operand2, module.Enums[operand].Variants.Count, "variant"))
                        return false;
                    pops = module.Enums[operand].Variants[operand2].PayloadTypes.Count;
                    return true;
                case OpCode.IsEnumVariant:
                    pops = 1;
                    return InRange(index, instruction, operand, module.Enums.Count, "enum") &&
                           InRange(index, instruction, operand2, module.Enums[operand].Variants.Count, "variant");
                case OpCode.GetEnumPayload:
                    pops = 1;
                    return Count(index, instruction, operand, int.MaxValue);
                case OpCode.MakeRecord:
                    if (!InRange(index, instruction, operand, module.Records.Count, "record"))
                        return false;
                    if (operand2 != module.Records[operand].Fields.Count)
                    {
                        Code(index, $"MakeRecord with {operand2} field(s) for '{module.Records[operand].Name}', " +
                                    $"which has {module.Records[operand].Fields.Count}.");
                        return false;
                    }
                    pops = operand2;
                    return true;
                case OpCode.CopyRecord:
                    pops = 1;
                    return InRange(index, instruction, operand, module.Records.Count, "record");
                case OpCode.GetRecordField:
                case OpCode.UpdateRecordField:
                    pops = instruction.OpCode == OpCode.GetRecordField ? 1 : 2;
                    return InRange(index, instruction, operand2, module.Records.Count, "record") &&
                           InRange(index, instruction, operand, module.Records[operand2].Fields.Count, "field");
                case OpCode.CreateCollection:
                {
                    FletValueKind kind = (FletValueKind)operand;
                    bool fromSource = kind is FletValueKind.PersistentList or FletValueKind.PersistentMap;
                    if (kind is not (FletValueKind.Set or FletValueKind.Deque or FletValueKind.PriorityQueue
                            or FletValueKind.PersistentList or FletValueKind.PersistentMap or FletValueKind.SortedSet
                            or FletValueKind.SortedMap or FletValueKind.SlotMap) ||
                        operand2 is not (0 or 1) || operand2 == 1 && !fromSource)
                    {
                        Code(index, $"CreateCollection of kind {operand} from {operand2} value(s).");
                        return false;
                    }
                    pops = operand2;
                    return true;
                }
                case OpCode.CallExtern:
                    Code(index, "CallExtern: a mod may not call native libraries.");
                    return false;
                default:
                    Code(index, $"opcode {instruction.OpCode} is not known to this verifier.");
                    return false;
            }
        }

        /// <summary>The cells a closure copies must exist in the frame that creates it.</summary>
        private bool ClosureCaptures(int index, FletFunction target, FletFunction? creator)
        {
            foreach (FletCapture capture in target.Captures)
            {
                bool valid = capture.Source switch
                {
                    FletCaptureSource.Global => capture.Slot < module.GlobalNames.Count,
                    FletCaptureSource.Local => creator is not null && creator.CapturedLocals.Contains(capture.Slot),
                    FletCaptureSource.Upvalue => creator is not null && capture.Slot < creator.Captures.Count,
                    _ => false
                };
                if (!valid)
                {
                    Code(index, $"MakeClosure of '{target.Name}' captures {capture.Source} {capture.Slot}, which the " +
                                "creating frame does not hold.");
                    return false;
                }
            }
            return true;
        }

        private bool Native(int index, int id, int argumentCount)
        {
            if ((uint)id >= (uint)host.GetFunctionCount())
            {
                Code(index, $"CallNative names native function {id} of {host.GetFunctionCount()}.");
                return false;
            }
            NativeFunctionDescriptor native = host.GetFunction(id);
            if (argumentCount < native.MinimumArguments ||
                native.MaximumArguments >= 0 && argumentCount > native.MaximumArguments)
            {
                Code(index, $"CallNative passes {argumentCount} argument(s) to '{native.QualifiedName}'.");
                return false;
            }
            if (ImportRefusal(native) is { } refusal && _refusedImports.Add(native.QualifiedName))
            {
                if (!Full)
                    Errors.Add(new FletVerificationError(ImportCode, refusal, index));
            }
            return true;
        }

        private string? ImportRefusal(NativeFunctionDescriptor native)
        {
            if (host.TryGetModuleInfo(native.ModuleName, out FletModuleInfo? info) && info?.Capability is { } capability)
            {
                if (grantedCapabilities is not null)
                {
                    return grantedCapabilities.Contains(capability)
                        ? null
                        : $"the code calls '{native.QualifiedName}', of module '{native.ModuleName}', which needs the " +
                          $"'{capability}' capability, and it was not given that capability.";
                }
                return $"the code calls '{native.QualifiedName}', of module '{native.ModuleName}', which needs the " +
                       $"'{capability}' capability: a mod reaches the world only through the game's API.";
            }
            if (allowedModules is not null && !allowedModules.Contains(native.ModuleName))
            {
                return $"the code calls '{native.QualifiedName}', and the game does not let mods use module " +
                       $"'{native.ModuleName}' (allowed: {string.Join(", ", allowedModules.Order(StringComparer.Ordinal))}).";
            }
            return null;
        }
    }
}
