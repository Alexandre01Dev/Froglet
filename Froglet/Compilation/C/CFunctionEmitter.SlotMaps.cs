using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// SlotMap emitted natively: generational handles over a dense array, the runtime's <c>froglet_slots_*</c>
/// reproducing FletSlotMap handle for handle. A handle is an Int the program holds, so every member takes one
/// that is statically an Int; any other is refused rather than checked at run time.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>The handle argument at a depth, when it is statically an Int.</summary>
    private string? TrySlotHandle(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (CValueModel.TryGetCType(module, Effective(state, depth)) != "int64_t")
        {
            reason = UnsupportedCollection("a SlotMap handle that is not statically an Int");
            return null;
        }
        return TryPeek(state, depth, out string? handle, out reason) ? handle : null;
    }

    /// <summary>The value a live handle names, where it lies, or FLET2509 for a stale one.</summary>
    private string EmitLiveSlot(int index, string cell, CValueModel.CollectionLayout layout, string handle)
    {
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_slots_find(").Append(cell).Append(", &")
            .Append(layout.DefinitionName).Append(", ").Append(handle).AppendLine(");");
        _body.Append("    if (").Append(address).AppendLine(" == NULL) {");
        _body.AppendLine("        froglet_fail(status, FROGLET_SLOT_STALE, \"SlotMap has no live value for this handle: it was removed, or never issued.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return address;
    }

    private bool TryEmitSlotMapMethod(int index, FlowState state, int depth, int receiver, string slots, string name,
        int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.ListElement element = layout.Element!;
        string definition = "&" + layout.DefinitionName;
        switch (name, arguments)
        {
            case ("insert", 1):
            {
                if (!TryElementValue(state, depth - 1, element, out string? value, out reason, consumer: index))
                    return false;
                string cell = PinCell(index, slots, layout);
                string handle = $"x{index}_handle";
                Declare(handle, "int64_t", owned: false);
                _body.Append("    ").Append(handle).Append(" = froglet_slots_insert(").Append(cell).Append(", ")
                    .Append(definition).AppendLine(", status);");
                _body.Append("    if (").Append(handle).Append(" < 0) goto ").Append(EpilogueLabel).AppendLine(";");
                _body.Append("    *(").Append(element.CType).Append(" *)(void *)froglet_slots_at(").Append(cell).Append(", ")
                    .Append(definition).Append(", ").Append(cell).Append("->count - 1) = ")
                    .Append(ElementWrite(element, value!)).AppendLine(";");
                ForgetSlot(receiver);
                if (IsDroppedResult(index))
                    return true;
                return TryStore(index, receiver, handle, IntegerType, owned: false, out reason);
            }

            case ("get", 1):
            {
                if (TrySlotHandle(state, depth - 1, out reason) is not { } handle)
                    return false;
                string address = DeclareAddress(index);
                _body.Append("    ").Append(address).Append(" = froglet_slots_find(").Append(CellOf(slots, layout))
                    .Append(", ").Append(definition).Append(", ").Append(handle).AppendLine(");");
                ForgetSlot(receiver);
                // A record of scalars is boxed into a cell of its own, which the slot then owns.
                if (element.IsRecord)
                {
                    return TryStoreOwnedCall(index, receiver,
                        $"({address} != NULL ? froglet_inline_record_read(&{CValueModel.RecordDefinitionName(element.RecordId)}, {address}) : froglet_null())",
                        out reason);
                }
                string boxed = element.HoldsReferences
                    ? $"({address} != NULL ? *(FrogletValue *)(void *){address} : froglet_null())"
                    : $"({address} != NULL ? froglet_element_boxed(&{layout.DefinitionName}, {address}) : froglet_null())";
                return TryStore(index, receiver, boxed, IlValueType.Dynamic, owned: false, out reason);
            }

            case ("contains", 1):
            {
                if (TrySlotHandle(state, depth - 1, out reason) is not { } handle)
                    return false;
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"(froglet_slots_resolve({CellOf(slots, layout)}, {handle}) >= 0)",
                    BooleanType, owned: false, out reason);
            }

            case ("set", 2):
            {
                if (TrySlotHandle(state, depth - 2, out reason) is not { } handle ||
                    !TryElementValue(state, depth - 1, element, out string? value, out reason))
                    return false;
                string cell = PinCell(index, slots, layout);
                string address = DeclareAddress(index);
                _body.Append("    ").Append(address).Append(" = froglet_slots_find(").Append(cell).Append(", ")
                    .Append(definition).Append(", ").Append(handle).AppendLine(");");
                _body.Append("    if (").Append(address).AppendLine(" != NULL) {");
                EmitElementOverwrite(address, element, value!);
                _body.Append("        froglet_version_touch(&").Append(cell).AppendLine("->version);");
                _body.AppendLine("    }");
                ForgetSlot(receiver);
                if (IsDroppedResult(index))
                    return true;
                return TryStore(index, receiver, $"({address} != NULL)", BooleanType, owned: false, out reason);
            }

            case ("remove", 1):
            {
                if (TrySlotHandle(state, depth - 1, out reason) is not { } handle)
                    return false;
                ForgetSlot(receiver);
                string remove = $"froglet_slots_remove({CellOf(slots, layout)}, {definition}, {handle})";
                if (IsDroppedResult(index))
                {
                    _body.Append("    (void)").Append(remove).AppendLine(";");
                    return true;
                }
                return TryStore(index, receiver, remove, BooleanType, owned: false, out reason);
            }

            case ("handleAt", 1):
            {
                if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t" ||
                    !TryPeek(state, depth - 1, out string? position, out reason))
                {
                    reason ??= UnsupportedCollection("a handleAt position that is not statically an Int");
                    return false;
                }
                string cell = PinCell(index, slots, layout);
                _body.Append("    if ((uint64_t)(").Append(position).Append(") >= (uint64_t)").Append(cell).AppendLine("->count) {");
                _body.AppendLine("        froglet_fail(status, FROGLET_LIST_INDEX, \"handleAt index must be an Int within the SlotMap's length.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"froglet_slots_handle_at({cell}, {position})", IntegerType,
                    owned: false, out reason);
            }

            case ("clear", 0):
                _body.Append("    froglet_slots_clear(").Append(CellOf(slots, layout)).Append(", ").Append(definition)
                    .AppendLine(");");
                return TryEmitVoidResult(index, receiver, out reason);

            default:
                reason = UnsupportedCollection($"the SlotMap method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    private bool TryEmitSlotMapGetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 2, out string? slots, out reason) ||
            TrySlotHandle(state, depth - 1, out reason) is not { } handle)
            return false;
        string cell = PinCell(index, slots!, layout);
        string address = EmitLiveSlot(index, cell, layout, handle);
        return TryPushStoredElement(index, depth - 2, address, layout.Element!, out reason);
    }

    private bool TryEmitSlotMapSetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 3, out string? slots, out reason) ||
            TrySlotHandle(state, depth - 2, out reason) is not { } handle ||
            !TryElementValue(state, depth - 1, layout.Element!, out string? value, out reason))
            return false;
        string cell = PinCell(index, slots!, layout);
        string address = EmitLiveSlot(index, cell, layout, handle);
        EmitElementOverwrite(address, layout.Element!, value!);
        _body.Append("    froglet_version_touch(&").Append(cell).AppendLine("->version);");
        return TryPushStoredElement(index, depth - 3, address, layout.Element!, out reason);
    }
}
