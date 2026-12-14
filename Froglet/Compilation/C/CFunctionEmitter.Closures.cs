using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// native-objects: function values, closures and capture cells.
/// </summary>
/// <remarks>
/// <para>
/// A captured variable lives in a cell, exactly as on the virtual machine: the function that declares it holds
/// a pointer to the current cell (<c>c3</c>), a closure holds the cells it captured, and a function value's
/// body receives its cells as leading parameters (<c>u0</c>). FreshLocalCell gives the variable a new cell,
/// which is what makes a closure made in a loop see that iteration's variable and not the last one.
/// </para>
/// <para>
/// A call to a function value whose function is known — it was made by a MakeClosure in this function, or it
/// sits in a local nothing but that MakeClosure ever writes — is a direct C call to the body with its cells.
/// Any other call goes through the closure's entry, which checks and unboxes the arguments as the virtual
/// machine checks them on entering a frame.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>The function a slot's function value is known to run, where it is.</summary>
    private readonly Dictionary<int, int> _knownClosures = [];

    private Dictionary<int, int>? _knownClosureLocals;

    /// <summary>Captured variables a store of another type was found into: the next round holds any value there.</summary>
    internal HashSet<(int Function, int Slot)> CellFailures { get; } = [];

    private bool IsCapturedSlot(int slot) => _function.CapturedLocals.Contains(slot);

    private static string CellExpression(int slot) => CObjectModel.CellName(slot);

    private static IlValueType CellIlType(string? cellType) => cellType switch
    {
        "int64_t" => IntegerType,
        "double" => IlValueType.FromDynamic(FletTypeFacts.Float),
        "bool" => IlValueType.Boolean,
        _ => IlValueType.Dynamic
    };

    /// <summary>The leading parameters of a function value's body: one cell per capture.</summary>
    private string CaptureParameters()
    {
        StringBuilder builder = new();
        for (int capture = 0; capture < _function.Captures.Count; capture++)
            builder.Append("FROGLET_MAYBE_UNUSED FrogletCell *").Append(CObjectModel.UpvalueName(capture)).Append(", ");
        return builder.ToString();
    }

    /// <summary>The cells of the variables this function captures, made on entry as the virtual machine makes them.</summary>
    private string EmitCellPrologue()
    {
        if (objects is null)
            return string.Empty;
        StringBuilder builder = new();
        foreach (string storage in _frameStorage)
            builder.Append("    ").AppendLine(storage);
        foreach (int slot in _function.CapturedLocals.Order())
        {
            string cell = CellExpression(slot);
            string? cellType = objects.CellType(functionId, slot);
            if (objects.IsFrameCell(functionId, slot))
            {
                builder.Append("    FrogletCell ").Append(cell).AppendLine("_frame;");
                builder.Append("    ").Append(cell).Append(" = froglet_cell_frame(&").Append(cell).Append("_frame, ")
                    .Append(cellType is null ? "true" : "false").AppendLine(");");
            }
            else
            {
                builder.Append("    ").Append(cell).Append(" = froglet_cell_new(")
                    .Append(cellType is null ? "true" : "false").AppendLine(", status);");
                builder.Append("    if (").Append(cell).Append(" == NULL) goto ").Append(EpilogueLabel).AppendLine(";");
            }
            if (slot >= typed.ParameterTypes.Length)
                continue;
            string parameter = CTypeNames.LocalName(slot);
            // A record passed by value arrives as its struct (p0), and the local of the same slot (v0) is never
            // filled from it: the cell gets the record boxed from the struct's members, as a materialisation
            // makes it. Assigning v0 left the cell null, and the closure's first field read failed with FLET2005.
            if (cellType is null && ByValueParameter(slot) is var byValueRecord and >= 0)
            {
                string cellStruct = CValueModel.RecordCellName(byValueRecord);
                builder.Append("    {\n        FrogletValue boxed = froglet_record_new_bare(&")
                    .Append(CValueModel.RecordDefinitionName(byValueRecord)).AppendLine(", status);")
                    .AppendLine("        if (status->code == NULL) {");
                string[] members = ByValueFields(byValueRecord, ByValueParameterName(slot));
                for (int field = 0; field < members.Length; field++)
                {
                    builder.Append("            ((").Append(cellStruct).Append(" *)froglet_as_record(boxed))->")
                        .Append(CValueModel.RecordFieldName(field)).Append(" = ").Append(members[field]).AppendLine(";");
                }
                builder.Append("            froglet_cell_assign(").Append(cell).AppendLine(", boxed);")
                    .AppendLine("        }")
                    .AppendLine("        froglet_release(&boxed);")
                    .AppendLine("    }")
                    .Append("    if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");
                continue;
            }
            // An enum parameter passed as its value struct is boxed into the cell, which holds a dynamic value; the
            // box's own count is given back once the cell holds it.
            if (cellType is null && CValueModel.TryGetCType(module, typed.ParameterTypes[slot]) is { } sumCType &&
                CValueModel.IsSumCType(sumCType) && CValueModel.TryGetSumLayoutByCName(module, sumCType) is { } layout)
            {
                UseBoxedEnum(layout.EnumId);
                _sumConversions.Add(sumCType);
                builder.Append("    {\n        FrogletValue boxed = ").Append(sumCType).Append("_box(").Append(parameter)
                    .AppendLine(", status);")
                    .Append("        froglet_cell_assign(").Append(cell).AppendLine(", boxed);")
                    .AppendLine("        froglet_release(&boxed);")
                    .AppendLine("    }")
                    .Append("    if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");
                continue;
            }
            // A struct parameter passed by value is boxed into the cell, which holds a dynamic value.
            if (cellType is null && CValueModel.TryGetCType(module, typed.ParameterTypes[slot]) is { } structCType &&
                CObjectModel.StructIdOfValueName(structCType) is >= 0 and var structId)
            {
                objects.UseBoxedStruct(structId);
                builder.Append("    {\n        FrogletValue boxed = ").Append(structCType).Append("_box(").Append(parameter)
                    .AppendLine(", status);")
                    .Append("        froglet_cell_assign(").Append(cell).AppendLine(", boxed);")
                    .AppendLine("        froglet_release(&boxed);")
                    .AppendLine("    }")
                    .Append("    if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");
                continue;
            }
            // An Error parameter is boxed the same way: the cell holds the boxed Error, or the instance it is.
            if (cellType is null && CValueModel.TryGetCType(module, typed.ParameterTypes[slot]) == CValueModel.ErrorCType)
            {
                builder.AppendLine("    {").Append("        FrogletValue boxed = froglet_error_box(").Append(parameter)
                    .AppendLine(", status);")
                    .Append("        froglet_cell_assign(").Append(cell).AppendLine(", boxed);")
                    .AppendLine("        froglet_release(&boxed);")
                    .AppendLine("    }")
                    .Append("    if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");
                continue;
            }
            builder.Append(cellType switch
            {
                "int64_t" => $"    {cell}->as.i64 = {parameter};\n",
                "double" => $"    {cell}->as.f64 = {parameter};\n",
                "bool" => $"    {cell}->as.b = {parameter};\n",
                _ => $"    froglet_cell_assign({cell}, {BoxParameter(slot)});\n"
            });
        }
        return builder.ToString();
    }

    private string BoxParameter(int slot)
    {
        string parameter = CTypeNames.LocalName(slot);
        return CValueModel.TryGetCType(module, typed.ParameterTypes[slot]) switch
        {
            "int64_t" => $"froglet_from_i64({parameter})",
            "double" => $"froglet_from_f64({parameter})",
            "bool" => $"froglet_from_bool({parameter})",
            _ => parameter
        };
    }

    /// <summary>The frame's hold on its cells, given back; and at the entry point, the cycles left behind.</summary>
    private string EmitObjectEpilogue()
    {
        StringBuilder builder = new();
        if (objects is not null)
        {
            foreach (int slot in _function.CapturedLocals.Order())
            {
                // A frame cell is never freed, but what it holds is given back.
                if (!objects.IsFrameCell(functionId, slot))
                    builder.Append("    froglet_cell_release(&").Append(CellExpression(slot)).AppendLine(");");
                else if (objects.CellType(functionId, slot) is null)
                    builder.Append("    if (").Append(CellExpression(slot)).Append(" != NULL) froglet_release(&")
                        .Append(CellExpression(slot)).AppendLine("->as.value);");
            }
        }
        // The program a unit is, natively, is its entry point: when it returns, whatever cycles are left in
        // the root buffer are collected, so a host sees no cell outlive the call. Acyclic code never fills the
        // buffer, and pays this one load.
        if (IsEntryPoint && programGlobals)
        {
            builder.Append(RuntimeErrorDispatch());
            // A whole program runs what its Futures queued, and its timers, before it returns; a library's host
            // runs them from its own loop.
            if (!PrivateLinkage)
                builder.AppendLine("    flet_futures_settle(status);");
        }
        if (IsEntryPoint)
        {
            // Error-class instances kept for the Errors made from them go back first: they may close cycles. The
            // kept texts of Errors whose message was computed (froglet_error_of_text) are in the same list.
            builder.AppendLine("    if (froglet_error_objects != NULL) froglet_error_objects_release();");
            builder.AppendLine("    if (froglet_cycle_root_count != 0) froglet_gc_at_return();");
            // The pressure event, if the program crossed its mark, and the end of the entry point's tick.
            builder.AppendLine("    froglet_world_safe_point();");
            builder.AppendLine("#ifdef FROGLET_FUEL").AppendLine("    froglet_fuel_end_tick();").AppendLine("#endif");
        }
        return builder.ToString();
    }

    /// <summary>
    /// What the virtual machine's DispatchUnhandledError does when a program ends on a failure: each
    /// one-parameter `runtime.error` handler runs, in order, on a reset caught-error stack, with the error — the
    /// thrown instance, for one — until a handler fails itself; the program still ends on the first failure.
    /// FLET9032 and FLET9033 are the native runtime's own stops, which the virtual machine never reaches, so no
    /// handler runs for them.
    /// </summary>
    private string RuntimeErrorDispatch()
    {
        List<Bytecode.FletEventHandler> handlers = module.EventHandlers
            .Where(handler => handler.EventName == FletCCompiler.RuntimeErrorEvent && handler.ParameterCount == 1)
            .ToList();
        if (handlers.Count == 0)
            return string.Empty;
        StringBuilder builder = new();
        builder.AppendLine("    if (status->code != NULL && strcmp(status->code, \"FLET9032\") != 0 &&");
        builder.AppendLine("            strcmp(status->code, \"FLET9033\") != 0) {");
        builder.AppendLine("        FrogletStatus failure = *status;");
        builder.AppendLine("        froglet_error_value raised = FLET_CATCH(&failure);");
        builder.AppendLine("        FrogletStatus inner = FROGLET_OK;");
        foreach (Bytecode.FletEventHandler handler in handlers)
        {
            string? name = calleeName(handler.FunctionId);
            string? parameter = calleeParameters(handler.FunctionId) is { Length: 1 } parameters
                ? CValueModel.TryGetCType(module, parameters[0])
                : null;
            if (name is null || parameter is null)
                continue;
            builder.AppendLine("        if (inner.code == NULL) {");
            builder.AppendLine("            froglet_caught_count = 0;");
            if (parameter == CValueModel.ErrorCType)
            {
                builder.Append("            (void)").Append(name).AppendLine("(raised, &inner);");
            }
            else
            {
                builder.AppendLine("            FrogletValue boxed = froglet_error_box(raised, &inner);");
                builder.Append("            if (inner.code == NULL) (void)").Append(name).AppendLine("(boxed, &inner);");
                builder.AppendLine("            froglet_release(&boxed);");
            }
            builder.AppendLine("        }");
        }
        builder.AppendLine("        (void)inner;");
        builder.AppendLine("    }");
        return builder.ToString();
    }

    private void DeclareCells()
    {
        foreach (int slot in _function.CapturedLocals)
            Declare(CellExpression(slot), "FrogletCell *", owned: false);
    }

    private bool TryEmitLoadCell(int index, int depth, string local, string cell, string? cellType,
        out FletCFallbackReason? reason)
    {
        _ = local;
        DeclareCells();
        string read = cellType switch
        {
            "int64_t" => $"{cell}->as.i64",
            "double" => $"{cell}->as.f64",
            "bool" => $"{cell}->as.b",
            _ => $"{cell}->as.value"
        };
        // A dynamic cell's value is retained into the slot: a call made before the slot is used could write
        // the cell through a closure and free what a borrow would still point at.
        return TryStore(index, depth, read, CellIlType(cellType), owned: false, out reason);
    }

    private bool TryEmitStoreCell(FlowState state, int depth, string cell, (int Function, int Slot) owner,
        out FletCFallbackReason? reason)
    {
        DeclareCells();
        string? cellType = objects!.CellType(owner.Function, owner.Slot);
        IlValueType valueType = Effective(state, depth - 1);
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (cellType is not null)
        {
            // The guess was that only this scalar is ever stored here. A store of anything else proves it
            // wrong: the cell is noted and the unit emitted again with a cell that holds any value.
            if (CValueModel.TryGetCType(module, valueType) != cellType)
            {
                CellFailures.Add(owner);
                _body.Append("    /* cell type contradicted: emitted again */").AppendLine();
                return true;
            }
            string member = cellType switch { "int64_t" => "i64", "double" => "f64", _ => "b" };
            _body.Append("    ").Append(cell).Append("->as.").Append(member).Append(" = ").Append(value).AppendLine(";");
            return true;
        }

        if (!TryConvert(value!, valueType, IlValueType.Dynamic, out string? boxed, out reason))
            return false;
        _body.Append("    froglet_cell_assign(").Append(cell).Append(", ").Append(boxed).AppendLine(");");
        return true;
    }

    private bool TryEmitFreshCell(int slot, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!IsCapturedSlot(slot))
        {
            reason = FletCFallbackReason.UnexpectedStack($"FreshLocalCell on slot {slot}, which holds no cell");
            return false;
        }
        DeclareCells();
        // A frame cell's next instance is the same storage, still holding the value — which is what the
        // virtual machine's fresh cell is given — and no live closure holds the previous one.
        if (objects!.IsFrameCell(functionId, slot))
            return true;
        _body.Append("    if (!froglet_cell_fresh(&").Append(CellExpression(slot)).Append(", status)) goto ")
            .Append(EpilogueLabel).AppendLine(";");
        return true;
    }

    private bool TryEmitLoadUpvalue(int index, int capture, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (objects!.CaptureOwner(functionId, capture) is not { } owner)
        {
            reason = ObjectsUnsupported("a capture whose variable is not in a frame the unit emits");
            return false;
        }
        return TryEmitLoadCell(index, depth, string.Empty, CObjectModel.UpvalueName(capture),
            objects.CellType(owner.Function, owner.Slot), out reason);
    }

    private bool TryEmitStoreUpvalue(int capture, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (objects!.CaptureOwner(functionId, capture) is not { } owner)
        {
            reason = ObjectsUnsupported("a capture whose variable is not in a frame the unit emits");
            return false;
        }
        return TryEmitStoreCell(state, depth, CObjectModel.UpvalueName(capture), owner, out reason);
    }

    private bool TryEmitMakeClosure(int index, Instruction instruction, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        int lambda = instruction.Operand;
        if ((uint)lambda >= (uint)module.Functions.Count || calleeName(lambda) is null)
        {
            reason = new FletCFallbackReason("FLETC1505",
                $"'{_function.Name}' makes a function value the C backend could not emit.");
            return false;
        }
        FletFunction function = module.Functions[lambda];
        objects!.UseLambda(lambda);
        DeclareCells();

        string scratch = Scratch(depth);
        if (objects.IsFrameSite(functionId, index))
        {
            string storage = $"k{index}_frame";
            _frameStorage.Add($"union {{ FrogletClosure closure; unsigned char bytes[sizeof(FrogletClosure) + " +
                $"{Math.Max(function.Captures.Count, 1)} * sizeof(FrogletCell *)]; }} {storage};");
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_closure_frame(&").Append(storage)
                .Append(".closure, &").Append(CObjectModel.FunctionDefinitionName(lambda)).AppendLine("));");
        }
        else
        {
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_closure_new(&")
                .Append(CObjectModel.FunctionDefinitionName(lambda)).Append(", ")
                .Append(objects.IsCyclicClosure(lambda) ? "true" : "false").AppendLine(", status));");
            EmitStatusCheck();
        }
        for (int capture = 0; capture < function.Captures.Count; capture++)
        {
            FletCapture source = function.Captures[capture];
            string cell = source.Source switch
            {
                FletCaptureSource.Local when IsCapturedSlot(source.Slot) => CellExpression(source.Slot),
                FletCaptureSource.Upvalue when source.Slot < _function.Captures.Count => CObjectModel.UpvalueName(source.Slot),
                FletCaptureSource.Global when programGlobals && (uint)source.Slot < (uint)module.GlobalNames.Count =>
                    $"froglet_global_cell(&{CTypeNames.GlobalCellName(source.Slot)}, status)",
                _ => string.Empty
            };
            if (cell.Length == 0)
            {
                reason = ObjectsUnsupported("a closure capturing a global outside a whole program");
                return false;
            }
            _body.Append("    froglet_closure_capture(").Append(scratch).Append(", ").Append(capture).Append(", ")
                .Append(cell).AppendLine(");");
        }

        if (!TryStoreOwnedFromScratch(index, depth, scratch, out reason))
            return false;
        if (!_fused.Contains(index + 1))
            _knownClosures[depth] = lambda;
        return true;
    }

    /// <summary>
    /// The locals that only ever hold one function's closure: written once, by a store of what a MakeClosure
    /// right before it made, never referenced, never captured. A call through one is a direct call.
    /// </summary>
    private int? KnownClosureLocal(int local)
    {
        _knownClosureLocals ??= ComputeKnownClosureLocals();
        return _knownClosureLocals.TryGetValue(local, out int lambda) ? lambda : null;
    }

    private Dictionary<int, int> ComputeKnownClosureLocals()
    {
        Dictionary<int, int> known = [];
        Dictionary<int, int> stores = [];
        HashSet<int> excluded = [];
        Dictionary<int, int> jumpsInto = [];
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            switch (instruction.OpCode)
            {
                case OpCode.StoreLocal:
                    stores[instruction.Operand] = stores.TryGetValue(instruction.Operand, out int count) ? count + 1 : 1;
                    break;
                case OpCode.CreateLocalReference:
                    excluded.Add(instruction.Operand);
                    break;
                case OpCode.Jump or OpCode.JumpIfFalse:
                    jumpsInto[instruction.Operand] = jumpsInto.TryGetValue(instruction.Operand, out int jumps) ? jumps + 1 : 1;
                    break;
            }
        }

        for (int index = _function.EntryPoint + 1; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode != OpCode.StoreLocal || stores[instruction.Operand] != 1 ||
                excluded.Contains(instruction.Operand) || IsCapturedSlot(instruction.Operand) ||
                instruction.Operand < typed.ParameterTypes.Length)
                continue;
            Instruction previous = module.Instructions[index - 1];
            int? lambda = null;
            if (previous.OpCode == OpCode.MakeClosure && !jumpsInto.ContainsKey(index))
                lambda = previous.Operand;
            else if (previous is { OpCode: OpCode.Jump } && previous.Operand == index &&
                     jumpsInto.GetValueOrDefault(index) == 1 && index - 2 >= _function.EntryPoint &&
                     module.Instructions[index - 2].OpCode == OpCode.MakeClosure &&
                     !jumpsInto.ContainsKey(index - 1))
                lambda = module.Instructions[index - 2].Operand;
            if (lambda is { } value)
                known[instruction.Operand] = value;
        }
        return known;
    }

    private bool TryEmitLoadKnownClosure(int index, int local, int depth, int lambda, out FletCFallbackReason? reason)
    {
        IlValueType localType = typed.LocalTypes[local] ?? IlValueType.Dynamic;
        if (!TryDeclareLocal(local, localType, out reason))
            return false;
        if (!TryBorrow(index, depth, CTypeNames.LocalName(local), localType, out reason, loanRoot: local))
            return false;
        _knownClosures[depth] = lambda;
        return true;
    }

    /// <summary>
    /// CallValue. A known function is called directly with its cells and typed arguments — after the kind check
    /// for a local that could still hold null; any other target goes through its closure's entry.
    /// </summary>
    private bool TryEmitCallValue(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int argumentCount = instruction.Operand2;
        int targetDepth = depth - argumentCount - 1;
        if (!IsDynamicValue(Effective(state, targetDepth)))
        {
            reason = ObjectsUnsupported($"a call of a '{Effective(state, targetDepth).DisplayName}'");
            return false;
        }

        // A local could still hold null; a parameter this specialisation was made for holds the function.
        bool fromLocal = IsBorrowed(targetDepth) && _loanRoots.TryGetValue(targetDepth, out int targetRoot) &&
            KnownParameterClosures?.ContainsKey(targetRoot) != true;
        if (_knownClosures.TryGetValue(targetDepth, out int lambda) &&
            TryEmitKnownCall(index, state, depth, targetDepth, lambda, checkKind: fromLocal, out reason, out _))
        {
            return true;
        }
        if (reason is not null)
            return false;
        if (TryEmitTypedCall(index, state, depth, targetDepth, out reason) is { } typedCall)
            return typedCall;

        if (!TryPeek(state, targetDepth, out string? target, out reason))
            return false;
        string closure = $"k{index}";
        Declare(closure, "FrogletClosure *", owned: false);
        _body.Append("    ").Append(closure).Append(" = froglet_function_target(").Append(target).Append(", ")
            .Append(argumentCount).AppendLine(", status);");
        EmitStatusCheck();

        StringBuilder arguments = new();
        for (int argument = 0; argument < argumentCount; argument++)
        {
            int slot = targetDepth + 1 + argument;
            if (!TryPeek(state, slot, out string? value, out reason))
                return false;
            if (!TryConvert(value!, Effective(state, slot), IlValueType.Dynamic, out string? boxed, out reason))
                return false;
            arguments.Append(argument == 0 ? string.Empty : ", ").Append(boxed);
        }

        string scratch = Scratch(targetDepth);
        string argumentArray = $"a{index}";
        ForgetObjectSlotsFrom(targetDepth);
        _body.AppendLine("    {");
        _body.Append("        FrogletValue ").Append(argumentArray).Append('[').Append(Math.Max(argumentCount, 1))
            .Append("] = { ").Append(argumentCount == 0 ? "{ { 0 }, 0, 0 }" : arguments.ToString()).AppendLine(" };");
        _body.Append("        froglet_move(&").Append(scratch).Append(", ").Append(closure).Append("->definition->invoke(")
            .Append(closure).Append(", ").Append(argumentArray).AppendLine(", status));");
        _body.AppendLine("    }");
        EmitStatusCheck();
        return TryStoreOwnedFromScratch(index, targetDepth, scratch, out reason);
    }

    /// <summary>
    /// A call whose target's static type is a function type: the value satisfies exactly that signature —
    /// every way into a slot of that type checks it — so it is a function of those parameters, and the call
    /// goes through its typed entry with unboxed arguments and result. No argument array, no box to release,
    /// which is what lets clang inline a higher-order function like `apply` and see through it.
    /// </summary>
    private bool? TryEmitTypedCall(int index, FlowState state, int depth, int targetDepth, out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType targetType = Effective(state, targetDepth);
        if (targetType.DynamicTypeName is not { } signature || signature.EndsWith('?') ||
            CObjectModel.TryGetTypedSignature(module, signature) is not { } typedSignature ||
            typedSignature.Parameters.Length != depth - targetDepth - 1)
            return null;
        // Only a target whose type is trustworthy: a lent parameter or a value just checked against it, which is
        // what a slot of a function type always is; a local that could have been written through a ref is not.
        if (IsBorrowed(targetDepth) && _loanRoots.TryGetValue(targetDepth, out int root) && !IsUncountedLocal(root) &&
            module.Instructions.Skip(_function.EntryPoint).Take(typed.EndPoint - _function.EntryPoint)
                .Any(instruction => instruction.OpCode == OpCode.CreateLocalReference && instruction.Operand == root))
            return null;

        if (!TryPeek(state, targetDepth, out string? target, out reason))
            return false;
        StringBuilder arguments = new();
        for (int argument = 0; argument < typedSignature.Parameters.Length; argument++)
        {
            int slot = targetDepth + 1 + argument;
            IlValueType parameter = IlValueType.FromDynamic(FletTypeFacts.TryGetFunctionType(signature, out string[] names, out _)
                ? names[argument]
                : FletTypeFacts.Any);
            if (ConversionCanFail(Effective(state, slot), parameter))
                return null;
            if (!TryPeek(state, slot, out string? value, out reason) ||
                !TryConvert(value!, Effective(state, slot), parameter, out string? converted, out reason))
                return false;
            arguments.Append(", ").Append(converted);
        }

        string pointerType = $"{typedSignature.Result} (*)(FrogletClosure *, " +
            string.Concat(typedSignature.Parameters.Select(parameter => parameter + ", ")) + "FrogletStatus *)";
        string call = $"(({pointerType})froglet_as_closure({target})->typed)(froglet_as_closure({target})" +
            $"{arguments}, status)";
        ForgetObjectSlotsFrom(targetDepth);
        FletTypeFacts.TryGetFunctionType(signature, out _, out string resultName);
        IlValueType resultType = IlValueType.FromDynamic(resultName);
        if (typedSignature.Result == "FrogletValue")
        {
            string scratch = Scratch(targetDepth);
            _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(call).AppendLine(");");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, targetDepth, scratch, out reason);
        }
        if (!TryStore(index, targetDepth, call, resultType, owned: false, out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    /// <summary>
    /// For a specialisation of this function: the parameters known to hold a closure of one function, which
    /// every call made through them calls directly.
    /// </summary>
    internal IReadOnlyDictionary<int, int>? KnownParameterClosures { get; init; }

    /// <summary>The specialisations the calls of this function asked for: callee, and its known parameters.</summary>
    internal List<(int Callee, SortedDictionary<int, int> Known, string Name)> RequestedSpecialisations { get; } = [];

    /// <summary>
    /// The callee a call should name: a copy of it specialised on the closures it is passed, where this
    /// function knows which function a closure argument runs and the callee never writes that parameter. The
    /// copy calls through the parameter directly, so clang can inline a higher-order function's argument the
    /// way it inlines `apply(f, x)` in hand-written C; without it, the call stays behind a function pointer.
    /// </summary>
    private string SpecialisedCallee(int callee, int first, string name)
    {
        if (objects is null || calleeParameters(callee) is not { } parameters ||
            module.Functions[callee].Parameters.Count != parameters.Length)
            return name;
        SortedDictionary<int, int> known = [];
        for (int parameter = 0; parameter < parameters.Length; parameter++)
        {
            if (_knownClosures.TryGetValue(first + parameter, out int lambda) &&
                objects.IsLentParameterOf(callee, parameter) && IsDynamicValue(parameters[parameter]))
                known[parameter] = lambda;
        }
        if (known.Count == 0)
            return name;
        string specialised = name + string.Concat(known.Select(entry => $"_k{entry.Key}_{entry.Value}"));
        RequestedSpecialisations.Add((callee, known, specialised));
        return specialised;
    }

    private bool TryEmitKnownCall(int index, FlowState state, int depth, int targetDepth, int lambda, bool checkKind,
        out FletCFallbackReason? reason, out bool emitted)
    {
        reason = null;
        emitted = false;
        FletFunction function = module.Functions[lambda];
        int argumentCount = depth - targetDepth - 1;
        if (function.ParameterCount != argumentCount || calleeName(lambda) is not { } name ||
            calleeParameters(lambda) is not { } parameters)
            return false;
        // A direct call converts arguments at the call; one whose conversion could fail is left to the entry,
        // which checks it the way the virtual machine does.
        for (int argument = 0; argument < argumentCount; argument++)
        {
            int slot = targetDepth + 1 + argument;
            if (ConversionCanFail(Effective(state, slot), parameters[argument]) ||
                CValueModel.TryGetByValueRecord(module, parameters[argument]) >= 0 ||
                function.Parameters[argument].IsReference)
                return false;
            if ((function.Parameters[argument].RuntimeTypeName ?? function.Parameters[argument].TypeName) is { } contract &&
                IsDynamicValue(Effective(state, slot)) && !StaticallySatisfies(Effective(state, slot), contract) &&
                contract != FletTypeFacts.Any + "?")
                return false;
        }

        if (!TryPeek(state, targetDepth, out string? target, out reason))
            return false;
        if (checkKind)
        {
            _body.Append("    if (").Append(target).AppendLine(".kind != FROGLET_FUNCTION) {");
            _body.AppendLine("        froglet_fail(status, FROGLET_NOT_A_FUNCTION, \"The called value is not a function belonging to this runtime.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        StringBuilder call = new();
        call.Append(name).Append('(');
        for (int capture = 0; capture < function.Captures.Count; capture++)
            call.Append("froglet_as_closure(").Append(target).Append(")->captures[").Append(capture).Append("], ");
        for (int argument = 0; argument < argumentCount; argument++)
        {
            int slot = targetDepth + 1 + argument;
            if (!TryPeek(state, slot, out string? value, out reason) ||
                !TryConvert(value!, Effective(state, slot), parameters[argument], out string? converted, out reason))
                return false;
            call.Append(converted).Append(", ");
        }
        call.Append("status)");
        emitted = true;
        return TryEmitCallResult(index, state, targetDepth, lambda, call.ToString(), out reason);
    }
}
