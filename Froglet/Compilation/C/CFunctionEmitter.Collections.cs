using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// The collections beside List and Map emitted natively: construction, the members the standard library gives
/// them, indexing and iteration. Set, Deque and PriorityQueue are here; SortedSet and SortedMap in
/// CFunctionEmitter.SortedCollections.cs, PersistentList and PersistentMap in CFunctionEmitter.PersistentCollections.cs,
/// SlotMap in CFunctionEmitter.SlotMaps.cs. The runtime half is <c>froglet-rt-collections.h</c>; the layouts are
/// <see cref="CValueModel.CollectionLayout"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every member keeps the virtual machine's semantics — which operations move the version a loop checks, the failure
/// codes, the order ties pop in, the handles a SlotMap issues — because a native collection that agreed with the
/// interpreter except at one edge would be worse than one that refused.
/// </para>
/// <para>
/// The typed lowering knows a collection only by its instance type, which the check after its construction
/// names, and it types each member's result as the standard library declares it, mostly <c>Any</c>. The emitter
/// knows better: a <c>Deque&lt;Int&gt;</c>'s <c>popFront()</c> is an <c>int64_t</c>, read straight out of the
/// buffer, and it pushes it as one, so nothing is boxed for a value nobody needed dynamic.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    private static FletCFallbackReason UnsupportedCollection(string where) => new(
        "FLETC1513",
        $"The C backend does not emit {where} yet: its collections hold their elements by type, as its lists " +
        "and maps do.");

    private bool TryGetCollectionAt(FlowState state, int depth, out CValueModel.CollectionLayout? layout)
    {
        layout = depth >= 0 && depth < state.Stack.Count
            ? CValueModel.TryGetCollectionLayout(module, Effective(state, depth).DynamicTypeName)
            : null;
        if (layout is null)
            return false;
        UseCollection(layout);
        return true;
    }

    /// <summary>Records the static data a collection layout needs: its element's List definition and its own.</summary>
    private void UseCollection(CValueModel.CollectionLayout layout)
    {
        if (layout.Element is { } element)
            UseList(element);
        foreach ((string name, string text) in CValueModel.RenderCollectionDefinitions(layout))
            _unitDefinitions.TryAdd(name, text);
    }

    private static string CellOf(string value, CValueModel.CollectionLayout layout) => $"{layout.CellAccessor}({value})";

    /// <summary>
    /// Emits an instruction that involves one of these collections, or returns null when the instruction does
    /// not, and the rest of the emitter should have it.
    /// </summary>
    private bool? TryEmitCollectionInstruction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        switch (instruction.OpCode)
        {
            case OpCode.CreateCollection:
                return TryEmitCreateCollection(index, instruction, state, depth, out reason);

            case OpCode.CheckType when depth >= 1 &&
                                       CValueModel.TryGetCollectionLayout(module, MemberName(instruction)) is { } expected:
            {
                // A collection checked against the instance type it already is: its elements are stored by that
                // type, so the check cannot fail. A dynamic value gets the contract table's test, in the
                // general emitter, and is read out with its layout checked.
                if (TryGetCollectionAt(state, depth - 1, out CValueModel.CollectionLayout? source))
                {
                    if (source!.DefinitionName == expected.DefinitionName && source.Collection == expected.Collection)
                        return true;
                    reason = UnsupportedCollection($"a runtime check of a '{source.TypeName}' against '{expected.TypeName}'");
                    return false;
                }
                UseCollection(expected);
                return null;
            }

            case OpCode.GetNativeProperty when TryGetCollectionAt(state, depth - 1, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionProperty(index, instruction, state, depth, layout!, out reason);

            case OpCode.CallNativeMethod when TryGetCollectionAt(state, depth - instruction.Operand2 - 1,
                out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionMethod(index, instruction, state, depth, layout!, out reason);

            case OpCode.GetIndex when TryGetCollectionAt(state, depth - 2, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionGetIndex(index, state, depth, layout!, out reason);

            case OpCode.SetIndex when TryGetCollectionAt(state, depth - 3, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionSetIndex(index, state, depth, layout!, out reason);

            case OpCode.CreateIndexReference when TryGetCollectionAt(state, depth - 2, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionReference(index, state, depth, layout!, out reason);

            case OpCode.LoadReference when _virtualReferences.TryGetValue(depth - 1, out IndexReference? sortedLoaded) &&
                                           sortedLoaded is SortedReference sortedReference:
                return TryEmitSortedReferenceLoad(index, depth, sortedReference, out reason);

            case OpCode.StoreReference or OpCode.StoreReferenceDiscard
                when _virtualReferences.TryGetValue(depth - 2, out IndexReference? sortedStored) &&
                     sortedStored is SortedReference sortedTarget:
                return TryEmitSortedReferenceStore(index, instruction, state, depth, sortedTarget, out reason);

            case OpCode.LoadReference when _virtualReferences.TryGetValue(depth - 1, out IndexReference? loaded) &&
                                           loaded is CollectionReference collectionLoaded:
            {
                string address = EmitReferenceAddress(index, collectionLoaded);
                _virtualReferences.Remove(depth - 1);
                return TryPushStoredElement(index, depth - 1, address, collectionLoaded.Element, out reason);
            }

            case OpCode.StoreReference or OpCode.StoreReferenceDiscard
                when _virtualReferences.TryGetValue(depth - 2, out IndexReference? stored) &&
                     stored is CollectionReference collectionStored:
            {
                if (!TryElementValue(state, depth - 1, collectionStored.Element, out string? value, out reason))
                    return false;
                string address = EmitReferenceAddress(index, collectionStored);
                EmitElementOverwrite(address, collectionStored.Element, value!);
                _body.Append("    froglet_version_touch(&").Append(CellOf(collectionStored.List, collectionStored.Layout))
                    .AppendLine("->version);");
                _virtualReferences.Remove(depth - 2);
                ForgetSlot(depth - 2);
                if (instruction.OpCode == OpCode.StoreReferenceDiscard)
                    return true;
                return TryPushStoredElement(index, depth - 2, address, collectionStored.Element, out reason);
            }

            case OpCode.GetIterationVersion when TryGetCollectionAt(state, depth - 1, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionIteration(index, instruction, state, depth, layout!, out reason);
            case OpCode.GetIterationCount when TryGetCollectionAt(state, depth - 2, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionIteration(index, instruction, state, depth, layout!, out reason);
            case OpCode.GetIterationItem when TryGetCollectionAt(state, depth - 3, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionIteration(index, instruction, state, depth, layout!, out reason);
            case OpCode.GetIterationValue when TryGetCollectionAt(state, depth - 3, out CValueModel.CollectionLayout? layout):
                return TryEmitCollectionIteration(index, instruction, state, depth, layout!, out reason);

            default:
                return null;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Construction
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>Deque&lt;Int&gt;()</c> and the others. The instruction carries the kind only; the check the compiler puts
    /// after it names the instance type, and is fused into it, satisfied by construction.
    /// </summary>
    private bool TryEmitCreateCollection(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string kind = ((FletValueKind)instruction.Operand).ToString();
        // The gradual form (`Deque()`, as std.sync's Channel makes its queues) has no check after it: its
        // elements are any value.
        bool fusedCheck = index + 1 < typed.EndPoint && !_labels.Contains(index + 1) &&
            module.Instructions[index + 1] is { OpCode: OpCode.CheckType };
        CValueModel.CollectionLayout? found = fusedCheck
            ? CValueModel.TryGetCollectionLayout(module, MemberName(module.Instructions[index + 1]))
            : instruction.Operand2 == 0 ? CValueModel.TryGetCollectionLayout(module, kind) : null;
        if (found is not { } layout)
        {
            reason = UnsupportedCollection($"a {kind} whose element type is not known statically, or not held by type");
            return false;
        }
        if (PersistentRefusal(layout) is { } refusal)
        {
            reason = refusal;
            return false;
        }
        UseCollection(layout);
        if (instruction.Operand2 != 0)
            return TryEmitPersistentFromSource(index, state, depth, layout, out reason);

        string scratch = Scratch(depth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(CollectionConstructor(layout)).AppendLine(");");
        EmitStatusCheck();
        // A collection whose type can reach itself carries the mark the cycle collector traces by.
        if (objects?.IsCyclicType(layout.TypeName) == true)
            _body.Append("    ").Append(scratch).AppendLine(".auxiliary = FROGLET_AUX_CYCLIC;");
        ForgetSlot(depth);
        if (!fusedCheck)
            return TryStoreOwnedFromScratch(index, depth, scratch, out reason);
        _fused.Add(index + 1);
        return TryStoreOwnedFromScratch(index + 1, depth, scratch, out reason);
    }

    /// <summary>The runtime call that makes an empty collection of a layout, with a count of one for its maker.</summary>
    private static string CollectionConstructor(CValueModel.CollectionLayout layout) => layout.Collection switch
    {
        FletTypeFacts.Deque => $"froglet_deque_new(&{layout.DefinitionName}, status)",
        FletTypeFacts.PriorityQueue => $"froglet_queue_new(&{layout.DefinitionName}, status)",
        FletTypeFacts.SortedSet or FletTypeFacts.SortedMap =>
            $"froglet_sorted_new(&{layout.DefinitionName}, {layout.KindName}, status)",
        FletTypeFacts.PersistentList => $"froglet_vector_new(&{layout.DefinitionName}, status)",
        FletTypeFacts.PersistentMap => $"froglet_champ_new(&{layout.DefinitionName}, status)",
        FletTypeFacts.SlotMap => $"froglet_slots_new(&{layout.DefinitionName}, status)",
        _ => $"froglet_set_new(&{layout.DefinitionName}, status)"
    };

    /// <summary>A collection's length, as C: the count its cell keeps, or its tree's.</summary>
    private static string CountOf(string cell, CValueModel.CollectionLayout layout) =>
        layout.IsSorted ? $"froglet_sorted_count({cell})" : $"{cell}->count";

    // ---------------------------------------------------------------------------------------------------
    // Conversions
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A conversion into a collection, or null when none is involved. A collection of the same layout is no
    /// conversion; a dynamic value — a global, which a whole program holds as one — is read out with its kind
    /// and layout checked, which only fails on a compiler bug: FLET9031, as for a map.
    /// </summary>
    private bool? TryConvertCollection(string expression, IlValueType source, IlValueType target,
        out string? converted, out FletCFallbackReason? reason)
    {
        converted = expression;
        reason = null;
        if (CValueModel.TryGetCollectionLayout(module, target.DynamicTypeName) is not { } targetLayout)
            return null;
        if (CValueModel.TryGetCollectionLayout(module, source.DynamicTypeName) is { } sourceLayout)
        {
            if (sourceLayout.DefinitionName == targetLayout.DefinitionName &&
                sourceLayout.Collection == targetLayout.Collection)
                return true;
            reason = UnsupportedCollection($"a conversion from '{source.DisplayName}' to '{target.DisplayName}'");
            return false;
        }
        if (CValueModel.TryGetCType(module, source) == "FrogletValue" && !source.IsNull && !source.IsString)
        {
            UseCollection(targetLayout);
            converted = $"froglet_expect_collection({expression}, {targetLayout.KindName}, " +
                $"&{targetLayout.DefinitionName}, status)";
            return true;
        }
        reason = UnsupportedCollection($"a conversion from '{source.DisplayName}' to '{target.DisplayName}'");
        return false;
    }

    /// <summary>Whether a conversion reads a collection out of a dynamic slot, which checks the layout.</summary>
    private bool IsCheckedCollectionConversion(IlValueType source, IlValueType target) =>
        CValueModel.TryGetCollectionLayout(module, target.DynamicTypeName) is not null &&
        CValueModel.TryGetCollectionLayout(module, source.DynamicTypeName) is null && !source.IsNull &&
        CValueModel.TryGetCType(module, source) == "FrogletValue";

    // ---------------------------------------------------------------------------------------------------
    // Elements
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Pushes the element stored at an address — a variable the caller computed — in its own representation:
    /// a scalar read out, a record of scalars as a virtual record whose fields are copied out, a reference
    /// with a count of its own taken.
    /// </summary>
    private bool TryPushStoredElement(int index, int depth, string address, CValueModel.ListElement element,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string stored = $"(*({element.CType} *)(void *)({address}))";
        if (!element.IsRecord)
        {
            ForgetSlot(depth);
            return TryStore(index, depth, stored, element.SlotType, owned: false, out reason);
        }

        string[] types = CValueModel.TryGetTypedFieldCTypes(module, module.Records[element.RecordId])!;
        string[] variables = new string[types.Length];
        for (int field = 0; field < types.Length; field++)
        {
            variables[field] = $"r{index}_f{field}";
            Declare(variables[field], types[field], owned: false);
            _body.Append("    ").Append(variables[field]).Append(" = ").Append(stored).Append('.')
                .Append(CValueModel.RecordFieldName(field)).AppendLine(";");
        }
        _usedRecords.Add(element.RecordId);
        SetVirtualSlot(depth, new VirtualRecord(element.RecordId, variables, DeclaredFieldTypes(element.RecordId)));
        return true;
    }

    /// <summary>Overwrites a stored element in place: a reference's old count goes, the new one is taken.</summary>
    private void EmitElementOverwrite(string address, CValueModel.ListElement element, string value)
    {
        if (element.HoldsReferences)
        {
            _body.Append("    froglet_assign((FrogletValue *)(void *)(").Append(address).Append("), ").Append(value)
                .AppendLine(");");
            return;
        }
        _body.Append("    *(").Append(element.CType).Append(" *)(void *)(").Append(address).Append(") = ").Append(value)
            .AppendLine(";");
    }

    /// <summary>Whether the next instruction drops what the one at <paramref name="index"/> pushes.</summary>
    private bool IsDroppedResult(int index) =>
        index + 1 < typed.EndPoint && !_labels.Contains(index + 1) && module.Instructions[index + 1].OpCode == OpCode.Pop;

    /// <summary>A void member's result: nothing when the next instruction drops it, else the null it is.</summary>
    private bool TryEmitVoidResult(int index, int receiver, out FletCFallbackReason? reason)
    {
        reason = null;
        if (IsDroppedResult(index))
        {
            ForgetSlot(receiver);
            return true;
        }
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        ForgetSlot(receiver);
        return TryStore(index, receiver, "froglet_null()", pushed, owned: false, out reason);
    }

    /// <summary>FLET2507, the standard library's failure for reading from an empty collection.</summary>
    private void EmitEmptyCheck(string count, string message)
    {
        _body.Append("    if (").Append(count).AppendLine(" == 0) {");
        _body.Append("        froglet_fail(status, FROGLET_COLLECTION_EMPTY, \"").Append(message).AppendLine("\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    /// <summary>Pins a collection's cell in a variable before an element read can take the receiver's slot.</summary>
    private string PinCell(int index, string receiver, CValueModel.CollectionLayout layout)
    {
        string pinned = $"x{index}_cell";
        Declare(pinned, layout.CellType + " *", owned: false);
        _body.Append("    ").Append(pinned).Append(" = ").Append(CellOf(receiver, layout)).AppendLine(";");
        return pinned;
    }

    private string DeclareAddress(int index, string suffix = "")
    {
        string address = $"x{index}_at{suffix}";
        Declare(address, "char *", owned: false);
        return address;
    }

    // ---------------------------------------------------------------------------------------------------
    // Properties and methods
    // ---------------------------------------------------------------------------------------------------

    private bool TryEmitCollectionProperty(int index, Instruction instruction, FlowState state, int depth,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        string name = MemberName(instruction);
        int receiver = depth - 1;
        if (!TryPeek(state, receiver, out string? value, out reason))
            return false;

        if (name == "length")
        {
            ForgetSlot(receiver);
            return TryStore(index, receiver, CountOf(CellOf(value!, layout), layout), IntegerType, owned: false,
                out reason);
        }

        if (layout.IsSorted)
            return TryEmitSortedProperty(index, receiver, value!, name, layout, out reason);
        if (layout.IsPersistentList)
            return TryEmitPersistentListProperty(index, receiver, value!, name, layout, out reason);

        if (layout.IsDeque && name is "front" or "back")
        {
            string cell = PinCell(index, value!, layout);
            EmitEmptyCheck($"{cell}->count", $"{name} requires a non-empty Deque.");
            string address = DeclareAddress(index);
            _body.Append("    ").Append(address).Append(" = froglet_deque_at(").Append(cell).Append(", &")
                .Append(layout.DefinitionName).Append(", ").Append(name == "front" ? "0" : $"{cell}->count - 1")
                .AppendLine(");");
            return TryPushStoredElement(index, receiver, address, layout.Element!, out reason);
        }

        reason = UnsupportedCollection($"the {layout.Collection} property '{name}'");
        return false;
    }

    private bool TryEmitCollectionMethod(int index, Instruction instruction, FlowState state, int depth,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        string name = MemberName(instruction);
        int arguments = instruction.Operand2;
        int receiver = depth - arguments - 1;
        if (!TryPeek(state, receiver, out string? value, out reason))
            return false;

        return layout.Collection switch
        {
            FletTypeFacts.Deque => TryEmitDequeMethod(index, state, depth, receiver, value!, name, arguments, layout,
                out reason),
            FletTypeFacts.PriorityQueue => TryEmitQueueMethod(index, state, depth, receiver, value!, name, arguments,
                layout, out reason),
            FletTypeFacts.SortedSet or FletTypeFacts.SortedMap when name == "range" && arguments == 2 =>
                TryEmitSortedRange(index, state, depth, receiver, value!, layout, out reason),
            FletTypeFacts.SortedSet or FletTypeFacts.SortedMap => TryEmitSortedMethod(index, state, depth, receiver,
                value!, name, arguments, layout, out reason),
            FletTypeFacts.PersistentList => TryEmitPersistentListMethod(index, state, depth, receiver, value!, name,
                arguments, layout, out reason),
            FletTypeFacts.PersistentMap => TryEmitPersistentMapMethod(index, state, depth, receiver, value!, name,
                arguments, layout, out reason),
            FletTypeFacts.SlotMap => TryEmitSlotMapMethod(index, state, depth, receiver, value!, name, arguments, layout,
                out reason),
            _ => TryEmitSetMethod(index, state, depth, receiver, value!, name, arguments, layout, out reason)
        };
    }

    private bool TryEmitDequeMethod(int index, FlowState state, int depth, int receiver, string deque, string name,
        int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.ListElement element = layout.Element!;
        string definition = "&" + layout.DefinitionName;
        switch (name, arguments)
        {
            case ("pushBack" or "pushFront", 1):
            {
                if (!TryElementValue(state, depth - 1, element, out string? item, out reason, consumer: index))
                    return false;
                string cell = PinCell(index, deque, layout);
                _body.Append("    if (!froglet_deque_reserve_one(").Append(cell).Append(", ").Append(definition)
                    .Append(", status)) goto ").Append(EpilogueLabel).AppendLine(";");
                string slot = name == "pushBack"
                    ? $"froglet_deque_back_slot({cell}, {definition})"
                    : $"froglet_deque_front_slot({cell}, {definition})";
                _body.Append("    *(").Append(element.CType).Append(" *)(void *)").Append(slot).Append(" = ")
                    .Append(ElementWrite(element, item!)).AppendLine(";");
                _body.Append("    froglet_deque_pushed(").Append(cell).AppendLine(");");
                return TryEmitVoidResult(index, receiver, out reason);
            }

            case ("popFront" or "popBack", 0):
            {
                string cell = PinCell(index, deque, layout);
                EmitEmptyCheck($"{cell}->count", $"{name}() requires a non-empty Deque.");
                // A popped value nobody reads is only dropped.
                if (IsDroppedResult(index))
                {
                    ForgetSlot(receiver);
                }
                else
                {
                    string address = DeclareAddress(index);
                    _body.Append("    ").Append(address).Append(" = froglet_deque_at(").Append(cell).Append(", ")
                        .Append(definition).Append(", ").Append(name == "popFront" ? "0" : $"{cell}->count - 1")
                        .AppendLine(");");
                    if (!TryPushStoredElement(index, receiver, address, element, out reason))
                        return false;
                }
                _body.Append("    froglet_deque_drop_").Append(name == "popFront" ? "front" : "back").Append('(')
                    .Append(cell).Append(", ").Append(definition).AppendLine(");");
                return true;
            }

            case ("clear", 0):
                _body.Append("    froglet_deque_clear(").Append(CellOf(deque, layout)).Append(", ").Append(definition)
                    .AppendLine(");");
                return TryEmitVoidResult(index, receiver, out reason);

            default:
                reason = UnsupportedCollection($"the Deque method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    private bool TryEmitQueueMethod(int index, FlowState state, int depth, int receiver, string queue, string name,
        int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.ListElement element = layout.Element!;
        string definition = "&" + layout.DefinitionName;
        switch (name, arguments)
        {
            case ("push", 2):
            {
                if (TryPriority(index, state, depth - 1, out reason) is not { } priority)
                    return false;
                if (!TryElementValue(state, depth - 2, element, out string? item, out reason, consumer: index, above: 1))
                    return false;
                string cell = PinCell(index, queue, layout);
                // Room first, then the entry: once the item's count is in the entry nothing can fail before the
                // queue holds it.
                _body.Append("    if (").Append(cell).Append("->count == ").Append(cell).Append("->capacity && !froglet_queue_grow(")
                    .Append(cell).Append(", ").Append(definition).Append(", status)) goto ").Append(EpilogueLabel)
                    .AppendLine(";");
                string entry = $"x{index}_entry";
                Declare(entry, layout.EntryName, owned: false);
                _body.Append("    ").Append(entry).Append(".priority = ").Append(priority).AppendLine(";");
                _body.Append("    ").Append(entry).Append(".sequence = 0;").AppendLine();
                _body.Append("    ").Append(entry).Append(".item = ").Append(ElementWrite(element, item!)).AppendLine(";");
                _body.Append("    (void)froglet_queue_push(").Append(cell).Append(", ").Append(definition).Append(", &")
                    .Append(entry).AppendLine(", status);");
                return TryEmitVoidResult(index, receiver, out reason);
            }

            case ("pop" or "peek", 0):
            {
                string cell = PinCell(index, queue, layout);
                EmitEmptyCheck($"{cell}->count", $"{name}() requires a non-empty PriorityQueue.");
                if (IsDroppedResult(index))
                {
                    ForgetSlot(receiver);
                }
                else
                {
                    string address = DeclareAddress(index);
                    _body.Append("    ").Append(address).Append(" = froglet_queue_root_item(").Append(cell).Append(", ")
                        .Append(definition).AppendLine(");");
                    if (!TryPushStoredElement(index, receiver, address, element, out reason))
                        return false;
                }
                if (name == "pop")
                    _body.Append("    froglet_queue_drop_root(").Append(cell).Append(", ").Append(definition).AppendLine(");");
                return true;
            }

            case ("clear", 0):
                _body.Append("    froglet_queue_clear(").Append(CellOf(queue, layout)).Append(", ").Append(definition)
                    .AppendLine(");");
                return TryEmitVoidResult(index, receiver, out reason);

            default:
                reason = UnsupportedCollection($"the PriorityQueue method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    /// <summary>
    /// A priority as the double the queue orders by. An Int or a Float is converted as Froglet's <c>&lt;</c>
    /// reads it; a dynamic value is checked to be a number first, with PriorityQueuePush's FLET3002; NaN is
    /// refused either way.
    /// </summary>
    private string? TryPriority(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth, out string? raw, out reason))
            return null;
        string? cType = CValueModel.TryGetCType(module, Effective(state, depth));
        string variable = $"x{index}_priority";
        Declare(variable, "double", owned: false);
        if (cType == "FrogletValue")
        {
            _body.Append("    if (!froglet_is_number(").Append(raw).AppendLine(")) {");
            _body.AppendLine("        froglet_fail(status, FROGLET_COLLECTION_ARGUMENT, \"push priority must be an Int or a Float other than NaN.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
            _body.Append("    ").Append(variable).Append(" = froglet_to_f64(").Append(raw).AppendLine(");");
        }
        else if (NumericShape(cType) is not null && cType != "uint64_t")
        {
            _body.Append("    ").Append(variable).Append(" = (double)(").Append(raw).AppendLine(");");
        }
        else
        {
            reason = UnsupportedCollection($"a priority of type '{Effective(state, depth).DisplayName}'");
            return null;
        }
        _body.Append("    if (!froglet_queue_priority_ok(").Append(variable).Append(", status)) goto ")
            .Append(EpilogueLabel).AppendLine(";");
        return variable;
    }

    private bool TryEmitSetMethod(int index, FlowState state, int depth, int receiver, string set, string name,
        int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.MapLayout keys = layout.Keys!;
        switch (name, arguments)
        {
            case ("add", 1):
            {
                if (TryMapKey(state, depth - 1, keys, out reason, store: true) is not { } key)
                    return false;
                _mapLookups.Clear();
                string added = $"x{index}_added";
                Declare(added, "int", owned: false);
                _body.Append("    ").Append(added).Append(" = froglet_set_add_").Append(keys.KeySuffix).Append('(')
                    .Append(MapOf(set)).Append(", &").Append(keys.DefinitionName).Append(", ").Append(key)
                    .AppendLine(", status);");
                _body.Append("    if (").Append(added).Append(" < 0) goto ").Append(EpilogueLabel).AppendLine(";");
                ForgetSlot(receiver);
                if (IsDroppedResult(index))
                    return true;
                return TryStore(index, receiver, $"({added} > 0)", BooleanType, owned: false, out reason);
            }

            case ("contains", 1):
            {
                if (TryMapKey(state, depth - 1, keys, out reason) is not { } key)
                    return false;
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"({FindCall(set, keys, key)} >= 0)", BooleanType, owned: false,
                    out reason);
            }

            case ("remove", 1):
            {
                if (TryMapKey(state, depth - 1, keys, out reason) is not { } key)
                    return false;
                _mapLookups.Clear();
                ForgetSlot(receiver);
                // An Int element is removed in one probe; any other is found, then removed from its slot.
                string remove = keys.KeySuffix == "i64"
                    ? $"froglet_map_remove_i64({MapOf(set)}, &{keys.DefinitionName}, {key})"
                    : $"froglet_map_remove({MapOf(set)}, {FindCall(set, keys, key)})";
                if (index + 1 < typed.EndPoint && !_labels.Contains(index + 1) &&
                    module.Instructions[index + 1].OpCode == OpCode.Pop)
                {
                    _body.Append("    (void)").Append(remove).AppendLine(";");
                    return true;
                }
                return TryStore(index, receiver, remove, BooleanType, owned: false, out reason);
            }

            case ("clear", 0):
                _mapLookups.Clear();
                _body.Append("    froglet_map_clear(").Append(MapOf(set)).AppendLine(");");
                return TryEmitVoidResult(index, receiver, out reason);

            default:
                reason = UnsupportedCollection($"the Set method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Indexing
    // ---------------------------------------------------------------------------------------------------

    private bool TryEmitCollectionGetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (layout.IsSortedMap)
            return TryEmitSortedGetIndex(index, state, depth, layout, out reason);
        if (layout.IsPersistent)
            return TryEmitPersistentGetIndex(index, state, depth, layout, out reason);
        if (layout.IsSlotMap)
            return TryEmitSlotMapGetIndex(index, state, depth, layout, out reason);
        if (!layout.IsDeque)
        {
            reason = UnsupportedCollection($"indexing into a '{layout.TypeName}'");
            return false;
        }
        if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t")
        {
            reason = UnsupportedCollection("a Deque index that is not statically an Int");
            return false;
        }
        if (!TryPeek(state, depth - 2, out string? deque, out reason) ||
            !TryPeek(state, depth - 1, out string? position, out reason))
            return false;
        string cell = PinCell(index, deque!, layout);
        string slot = EmitCountedSlot(index, $"{cell}->count", position!, "FROGLET_LIST_INDEX",
            "Deque index must be an Int within bounds.");
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_deque_at(").Append(cell).Append(", &")
            .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
        return TryPushStoredElement(index, depth - 2, address, layout.Element!, out reason);
    }

    private bool TryEmitCollectionSetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (layout.IsSortedMap)
            return TryEmitSortedSetIndex(index, state, depth, layout, out reason);
        if (layout.IsSlotMap)
            return TryEmitSlotMapSetIndex(index, state, depth, layout, out reason);
        if (!layout.IsDeque || CValueModel.TryGetCType(module, Effective(state, depth - 2)) != "int64_t")
        {
            reason = UnsupportedCollection($"an indexed assignment into a '{layout.TypeName}'");
            return false;
        }
        if (!TryPeek(state, depth - 3, out string? deque, out reason) ||
            !TryPeek(state, depth - 2, out string? position, out reason) ||
            !TryElementValue(state, depth - 1, layout.Element!, out string? value, out reason))
            return false;
        string cell = PinCell(index, deque!, layout);
        string slot = EmitCountedSlot(index, $"{cell}->count", position!, "FROGLET_LIST_INDEX",
            "Deque index must be an Int within bounds.");
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_deque_at(").Append(cell).Append(", &")
            .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
        EmitElementOverwrite(address, layout.Element!, value!);
        _body.Append("    froglet_version_touch(&").Append(cell).AppendLine("->version);");
        // SetIndex leaves the assigned value on the stack.
        return TryPushStoredElement(index, depth - 3, address, layout.Element!, out reason);
    }

    /// <summary>
    /// <c>deque[i] = v</c> and <c>deque[i] += v</c>: the deque and the index are captured now, as the virtual machine's
    /// reference value does, and the bounds are checked where the reference is read or written.
    /// </summary>
    private sealed record CollectionReference(string List, string Index, CValueModel.ListElement Element, int? LoanRoot,
        CValueModel.CollectionLayout Layout) : IndexReference(List, Index, Element, LoanRoot);

    private bool TryEmitCollectionReference(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (layout.IsSortedMap)
            return TryEmitSortedReference(index, state, depth, layout, out reason);
        if (!(layout.IsDeque || layout.IsSlotMap) || CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t")
        {
            reason = UnsupportedCollection($"an indexed assignment into a '{layout.TypeName}'");
            return false;
        }
        if (!TryPeek(state, depth - 2, out string? deque, out reason) ||
            !TryPeek(state, depth - 1, out string? position, out reason))
            return false;

        string dequeVariable = $"x{index}_list";
        string indexVariable = $"x{index}_index";
        bool lent = IsBorrowed(depth - 2);
        int? loanRoot = lent && _loanRoots.TryGetValue(depth - 2, out int root) ? root : null;
        Declare(dequeVariable, "FrogletValue", owned: !lent);
        Declare(indexVariable, "int64_t", owned: false);
        if (lent)
            _body.Append("    ").Append(dequeVariable).Append(" = ").Append(deque).AppendLine(";");
        else
            _body.Append("    froglet_move(&").Append(dequeVariable).Append(", froglet_take(&").Append(deque).AppendLine("));");
        _body.Append("    ").Append(indexVariable).Append(" = ").Append(position).AppendLine(";");

        ForgetSlot(depth - 2);
        _virtualReferences[depth - 2] = new CollectionReference(dequeVariable, indexVariable, layout.Element!, loanRoot,
            layout);
        return true;
    }

    /// <summary>The element a deque reference names, its position checked now, as an address in a variable.</summary>
    private string EmitReferenceAddress(int index, CollectionReference reference)
    {
        string cell = PinCell(index, reference.List, reference.Layout);
        // A SlotMap's reference names a handle, checked live where it is read or written.
        if (reference.Layout.IsSlotMap)
            return EmitLiveSlot(index, cell, reference.Layout, reference.Index);
        string slot = EmitCountedSlot(index, $"{cell}->count", reference.Index, "FROGLET_LIST_INDEX",
            "Deque index must be an Int within bounds.");
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_deque_at(").Append(cell).Append(", &")
            .Append(reference.Layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
        return address;
    }

    /// <summary>Checks a position against a count — negative positions counting from the end — into a variable.</summary>
    private string EmitCountedSlot(int index, string count, string position, string code, string message)
    {
        string slot = $"g{index}";
        Declare(slot, "int64_t", owned: false);
        _body.Append("    if (__builtin_expect((uint64_t)(").Append(position).Append(") < (uint64_t)(").Append(count)
            .Append("), 1)) ").Append(slot).Append(" = ").Append(position).AppendLine(";");
        _body.AppendLine("    else {");
        _body.Append("        ").Append(slot).Append(" = froglet_list_slot_counted(").Append(count).Append(", ")
            .Append(position).Append(", ").Append(code).Append(", \"").Append(message).AppendLine("\", status);");
        _body.Append("    ");
        EmitStatusCheck();
        _body.AppendLine("    }");
        return slot;
    }

    // ---------------------------------------------------------------------------------------------------
    // Iteration
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A `for` over a Deque or a Set, as the virtual machine walks it: by position, checking at every step that
    /// the version the loop started with has not moved — FLET2504 when it has.
    /// </summary>
    private bool TryEmitCollectionIteration(int index, Instruction instruction, FlowState state, int depth,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        int operands = instruction.OpCode switch
        {
            OpCode.GetIterationVersion => 1,
            OpCode.GetIterationCount => 2,
            _ => 3
        };
        int collectionDepth = depth - operands;
        if (layout.IsQueue)
        {
            reason = UnsupportedCollection("iterating over a PriorityQueue, which is not iterable");
            return false;
        }
        bool readsValue = instruction.OpCode == OpCode.GetIterationValue;
        if (readsValue && !layout.IsSortedMap && !layout.IsPersistentMap)
        {
            // The compiler names a value only over a map (FLET1473); the virtual machine fails with FLET2503.
            reason = UnsupportedCollection($"the values of a '{layout.TypeName}', which has none");
            return false;
        }
        if (!TryPeek(state, collectionDepth, out string? collection, out reason))
            return false;
        string cell = CellOf(collection!, layout);

        if (instruction.OpCode == OpCode.GetIterationVersion)
        {
            ForgetSlot(collectionDepth);
            // A persistent collection never changes: its version is zero, and no loop can see it move.
            return TryStore(index, collectionDepth, layout.IsPersistent ? "(int64_t)0" : $"(int64_t){cell}->version",
                IntegerType, owned: false, out reason);
        }

        if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t" ||
            !TryPeek(state, depth - 1, out string? version, out reason))
        {
            reason ??= UnsupportedCollection("an iteration version that is not an Int");
            return false;
        }
        if (!layout.IsPersistent)
        {
            _body.Append("    if ((int64_t)").Append(cell).Append("->version != ").Append(version).AppendLine(") {");
            _body.AppendLine("        froglet_fail(status, FROGLET_LIST_MODIFIED, \"A collection cannot be modified while it is being iterated.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        if (instruction.OpCode == OpCode.GetIterationCount)
        {
            ForgetSlot(collectionDepth);
            return TryStore(index, collectionDepth, CountOf(cell, layout), IntegerType, owned: false, out reason);
        }

        if (CValueModel.TryGetCType(module, Effective(state, depth - 2)) != "int64_t" ||
            !TryPeek(state, depth - 2, out string? position, out reason))
        {
            reason ??= UnsupportedCollection("an iteration index that is not an Int");
            return false;
        }
        string pinned = PinCell(index, collection!, layout);
        string slot = EmitCountedSlot(index, CountOf(pinned, layout), position!, "FROGLET_ITERATION_INDEX",
            "Collection bytecode contains an invalid iteration index.");
        if (layout.IsPersistent)
            return TryEmitPersistentIterationItem(index, collectionDepth, pinned, slot, layout, readsValue, out reason);
        if (layout.IsSorted && readsValue)
        {
            // The value beside the key just read at this position: the cursor is already on it.
            CValueModel.MapLayout sortedEntries = layout.Keys!;
            string value = DeclareAddress(index);
            _body.Append("    ").Append(value).Append(" = froglet_sorted_value_at(").Append(pinned).Append(", &")
                .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
            ForgetSlot(collectionDepth);
            return TryStore(index, collectionDepth, ValueAt(value, sortedEntries), sortedEntries.ValueType,
                owned: false, out reason);
        }
        if (layout.IsSorted)
        {
            // In key order, through the tree's cursor: O(1) a step for a loop that reads positions in order.
            CValueModel.MapLayout sortedKeys = layout.Keys!;
            string key = DeclareAddress(index);
            _body.Append("    ").Append(key).Append(" = froglet_sorted_key_at(").Append(pinned).Append(", &")
                .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
            ForgetSlot(collectionDepth);
            return TryStore(index, collectionDepth, KeyAt(key, sortedKeys), sortedKeys.KeyType, owned: false,
                out reason);
        }
        if (layout.IsSet)
        {
            CValueModel.MapLayout keys = layout.Keys!;
            UseMap(keys);
            _body.Append("    ").Append(slot).Append(" = froglet_map_iteration_slot(").Append(pinned).Append(", ")
                .Append(slot).AppendLine(");");
            ForgetSlot(collectionDepth);
            return TryStore(index, collectionDepth, $"(({keys.EntryName} *){pinned}->entries)[{slot}].key", keys.KeyType,
                owned: false, out reason);
        }
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(layout.IsSlotMap ? " = froglet_slots_at(" : " = froglet_deque_at(")
            .Append(pinned).Append(", &").Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
        return TryPushStoredElement(index, collectionDepth, address, layout.Element!, out reason);
    }
}
