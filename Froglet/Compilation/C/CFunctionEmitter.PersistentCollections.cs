using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// PersistentList and PersistentMap emitted natively: the shared-node trie and the CHAMP of
/// <c>froglet-rt-collections.h</c> behind every member, indexing and iteration.
/// </summary>
/// <remarks>
/// <para>
/// A member that makes a new collection — <c>add</c>, <c>set</c>, <c>removeLast</c>, <c>remove</c> — is a runtime
/// call whose result carries a count of its own, stored like any other owned value. The element or entry it adds is
/// written into a variable first, with a count of its own taken; the call hands that count to the new collection.
/// Every check that can fail comes before the count is taken, so a failure leaks nothing.
/// </para>
/// <para>
/// A persistent collection whose type could be on a reference cycle — one holding an Any, or a class whose fields
/// lead back to it — is refused: its nodes are shared between versions, and the cycle collector could not count
/// their edges (see the runtime). Every one emitted is acyclic, and freed by its count alone.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>Why a persistent collection is refused, or null when it can be emitted.</summary>
    private FletCFallbackReason? PersistentRefusal(CValueModel.CollectionLayout layout) =>
        layout.IsPersistent && objects?.IsCyclicType(layout.TypeName) == true
            ? new FletCFallbackReason("FLETC1513",
                $"The C backend does not emit a '{layout.TypeName}', whose elements can lead back to it: a persistent " +
                "collection's nodes are shared between its versions, and the cycle collector cannot count those edges.")
            : null;

    /// <summary>
    /// Whether the member call at <paramref name="index"/> may write into its receiver rather than copy it. The runtime's
    /// <c>_reuse</c> forms change the receiver in place when its count (and a node's) says nobody else holds it, and
    /// copy as before otherwise; that is only right when the old value is unreachable once the call returns:
    /// <list type="bullet">
    /// <item>the receiver's slot holds a count of its own — a local's last read takes its count
    /// (<c>current = current.set(...)</c> is usually this), or a temporary of a chain (<c>l.add(1).add(2)</c>) — and the
    /// call consumes the slot, so that count was the frame's only way to the old value;</item>
    /// <item>or it is lent by a counted local and the very next instruction stores the result back into that local,
    /// with no other loan of the local on the stack and no ref or closure reaching it.</item>
    /// </list>
    /// </summary>
    private bool ReusesReceiver(int index, int receiver)
    {
        if (!IsBorrowed(receiver))
            return true;
        if (index + 1 >= typed.EndPoint || _labels.Contains(index + 1) ||
            module.Instructions[index + 1] is not { OpCode: OpCode.StoreLocal } store ||
            !IsBorrowed(receiver) || !_loanRoots.TryGetValue(receiver, out int local) || local != store.Operand ||
            IsUncountedLocal(local) || IsCapturedSlot(local))
            return false;
        foreach ((int depth, int root) in _loanRoots)
        {
            if (depth != receiver && root == local && IsBorrowed(depth))
                return false;
        }
        for (int at = _function.EntryPoint; at < typed.EndPoint; at++)
        {
            if (module.Instructions[at] is { OpCode: OpCode.CreateLocalReference } reference && reference.Operand == local)
                return false;
        }
        return true;
    }

    /// <summary>A persistent collection built from a source: a List's elements, or a Map's entries, of the same layout.</summary>
    private bool TryEmitPersistentFromSource(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType sourceType = Effective(state, depth - 1);
        string? make = null;
        if (layout.IsPersistentList &&
            CValueModel.TryGetListElement(module, sourceType.DynamicTypeName) is { } sourceElement &&
            sourceElement.DefinitionName == layout.Element!.DefinitionName)
        {
            if (!TryPeek(state, depth - 1, out string? source, out reason))
                return false;
            make = $"froglet_vector_from_list({ListOf(source!)}, &{layout.DefinitionName}, status)";
        }
        else if (layout.IsPersistentMap &&
                 CValueModel.TryGetMapLayout(module, sourceType.DynamicTypeName) is { } sourceMap &&
                 sourceMap.KeyCType == layout.Keys!.KeyCType && sourceMap.ValueCType == layout.Keys.ValueCType &&
                 sourceMap.AnyKeys == layout.Keys.AnyKeys && sourceMap.AnyValues == layout.Keys.AnyValues)
        {
            if (!TryPeek(state, depth - 1, out string? source, out reason))
                return false;
            UseMap(sourceMap);
            make = $"froglet_champ_from_map({MapOf(source!)}, &{sourceMap.DefinitionName}, &{layout.DefinitionName}, status)";
        }
        if (make is null)
        {
            reason = UnsupportedCollection($"a '{layout.TypeName}' built from a '{sourceType.DisplayName}'");
            return false;
        }
        string scratch = Scratch(depth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(make).AppendLine(");");
        EmitStatusCheck();
        _fused.Add(index + 1);
        ForgetSlot(depth - 1);
        return TryStoreOwnedFromScratch(index + 1, depth - 1, scratch, out reason);
    }

    /// <summary>An element written into a variable with a count of its own, for a call that hands it over.</summary>
    private string DeclareOwnedElement(int index, CValueModel.ListElement element, string value)
    {
        string variable = $"x{index}_element";
        Declare(variable, element.CType, owned: false);
        _body.Append("    ").Append(variable).Append(" = ").Append(ElementWrite(element, value)).AppendLine(";");
        return variable;
    }

    private bool TryEmitPersistentListProperty(int index, int receiver, string list, string name,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        if (name != "last")
        {
            reason = UnsupportedCollection($"the PersistentList property '{name}'");
            return false;
        }
        string cell = PinCell(index, list, layout);
        EmitEmptyCheck($"{cell}->count", "last requires a non-empty PersistentList.");
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_vector_at(").Append(cell).Append(", &")
            .Append(layout.DefinitionName).Append(", ").Append(cell).AppendLine("->count - 1);");
        return TryPushStoredElement(index, receiver, address, layout.Element!, out reason);
    }

    private bool TryEmitPersistentListMethod(int index, FlowState state, int depth, int receiver, string list,
        string name, int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.ListElement element = layout.Element!;
        string definition = "&" + layout.DefinitionName;
        switch (name, arguments)
        {
            case ("add", 1):
            {
                if (!TryElementValue(state, depth - 1, element, out string? value, out reason, consumer: index))
                    return false;
                string cell = PinCell(index, list, layout);
                string owned = DeclareOwnedElement(index, element, value!);
                return TryStoreOwnedCall(index, receiver, ReusesReceiver(index, receiver)
                    ? $"froglet_vector_add_reuse({list}, {definition}, &{owned}, status)"
                    : $"froglet_vector_add({cell}, {definition}, &{owned}, status)", out reason);
            }

            case ("set", 2):
            {
                if (CValueModel.TryGetCType(module, Effective(state, depth - 2)) != "int64_t" ||
                    !TryPeek(state, depth - 2, out string? position, out reason))
                {
                    reason ??= UnsupportedCollection("a PersistentList position that is not statically an Int");
                    return false;
                }
                if (!TryElementValue(state, depth - 1, element, out string? value, out reason, consumer: index))
                    return false;
                string cell = PinCell(index, list, layout);
                string slot = EmitCountedSlot(index, $"{cell}->count", position!, "FROGLET_LIST_INDEX",
                    "PersistentList index must be an Int within bounds.");
                string owned = DeclareOwnedElement(index, element, value!);
                return TryStoreOwnedCall(index, receiver, ReusesReceiver(index, receiver)
                    ? $"froglet_vector_set_reuse({list}, {definition}, {slot}, &{owned}, status)"
                    : $"froglet_vector_set({cell}, {definition}, {slot}, &{owned}, status)", out reason);
            }

            case ("removeLast", 0):
            {
                string cell = PinCell(index, list, layout);
                EmitEmptyCheck($"{cell}->count", "removeLast() requires a non-empty PersistentList.");
                return TryStoreOwnedCall(index, receiver, $"froglet_vector_remove_last({cell}, {definition}, status)",
                    out reason);
            }

            case ("contains", 1):
            {
                if (!TryElementValue(state, depth - 1, element, out string? value, out reason, consumer: index))
                    return false;
                string probe = $"x{index}_element";
                Declare(probe, element.CType, owned: false);
                _body.Append("    ").Append(probe).Append(" = ").Append(value).AppendLine(";");
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"froglet_vector_contains({CellOf(list, layout)}, {definition}, &{probe})",
                    BooleanType, owned: false, out reason);
            }

            default:
                reason = UnsupportedCollection($"the PersistentList method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    private bool TryEmitPersistentMapMethod(int index, FlowState state, int depth, int receiver, string map,
        string name, int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.MapLayout keys = layout.Keys!;
        string definition = "&" + layout.DefinitionName;
        string cell = CellOf(map, layout);
        switch (name, arguments)
        {
            case ("containsKey", 1):
            {
                if (TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
                    return false;
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"(froglet_champ_find({cell}, {definition}, &{key}) != NULL)",
                    BooleanType, owned: false, out reason);
            }

            case ("get", 1 or 2):
            {
                if (TrySortedKey(index, state, receiver + 1, keys, out reason) is not { } key)
                    return false;
                string fallback = "froglet_null()";
                if (arguments == 2)
                {
                    if (!TryPeek(state, receiver + 2, out string? raw, out reason) ||
                        !TryConvert(raw!, Effective(state, receiver + 2), IlValueType.Dynamic, out string? boxed,
                            out reason))
                        return false;
                    fallback = boxed!;
                }
                string address = DeclareAddress(index);
                _body.Append("    ").Append(address).Append(" = froglet_champ_find(").Append(cell).Append(", ")
                    .Append(definition).Append(", &").Append(key).AppendLine(");");
                ForgetSlot(receiver);
                return TryStoreLookupResult(index, state, receiver, arguments, address, EntryValueAt(address, layout),
                    keys, fallback, out reason);
            }

            case ("set", 2):
            {
                if (TryMapKey(state, depth - 2, keys, out reason) is not { } key ||
                    TryMapValue(state, depth - 1, keys, out reason) is not { } value)
                    return false;
                string pinned = PinCell(index, map, layout);
                string entry = $"x{index}_entry";
                Declare(entry, layout.EntryName, owned: false);
                _body.Append("    ").Append(entry).Append(".key = ").Append(keys.TextKeys ? $"froglet_retain({key})" : key)
                    .AppendLine(";");
                _body.Append("    ").Append(entry).Append(".value = ")
                    .Append(keys.CountedValues ? $"froglet_retain({value})" : value).AppendLine(";");
                return TryStoreOwnedCall(index, receiver, ReusesReceiver(index, receiver)
                    ? $"froglet_champ_set_reuse({map}, {definition}, (const char *)&{entry}, status)"
                    : $"froglet_champ_set({pinned}, {definition}, (const char *)&{entry}, status)", out reason);
            }

            case ("remove", 1):
            {
                if (TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
                    return false;
                string pinned = PinCell(index, map, layout);
                return TryStoreOwnedCall(index, receiver, ReusesReceiver(index, receiver)
                    ? $"froglet_champ_remove_reuse({map}, {definition}, &{key}, status)"
                    : $"froglet_champ_remove({pinned}, {definition}, &{key}, status)", out reason);
            }

            default:
                reason = UnsupportedCollection($"the PersistentMap method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    /// <summary>The value of a persistent map's entry at an address.</summary>
    private static string EntryValueAt(string address, CValueModel.CollectionLayout layout) =>
        $"((({layout.EntryName} *)(void *)({address}))->value)";

    private static string EntryKeyAt(string address, CValueModel.CollectionLayout layout) =>
        $"((({layout.EntryName} *)(void *)({address}))->key)";

    private bool TryEmitPersistentGetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (layout.IsPersistentList)
        {
            if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t")
            {
                reason = UnsupportedCollection("a PersistentList index that is not statically an Int");
                return false;
            }
            if (!TryPeek(state, depth - 2, out string? list, out reason) ||
                !TryPeek(state, depth - 1, out string? position, out reason))
                return false;
            string cell = PinCell(index, list!, layout);
            string slot = EmitCountedSlot(index, $"{cell}->count", position!, "FROGLET_LIST_INDEX",
                "PersistentList index must be an Int within bounds.");
            string address = DeclareAddress(index);
            _body.Append("    ").Append(address).Append(" = froglet_vector_at(").Append(cell).Append(", &")
                .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
            return TryPushStoredElement(index, depth - 2, address, layout.Element!, out reason);
        }

        CValueModel.MapLayout keys = layout.Keys!;
        if (!TryPeek(state, depth - 2, out string? map, out reason) ||
            TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
            return false;
        string pinned = PinCell(index, map!, layout);
        string found = DeclareAddress(index);
        _body.Append("    ").Append(found).Append(" = froglet_champ_find(").Append(pinned).Append(", &")
            .Append(layout.DefinitionName).Append(", &").Append(key).AppendLine(");");
        _body.Append("    if (").Append(found).AppendLine(" == NULL) {");
        _body.AppendLine("        froglet_fail(status, FROGLET_MAP_MISSING_KEY, \"PersistentMap does not contain the key.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        ForgetSlot(depth - 2);
        return TryStore(index, depth - 2, EntryValueAt(found, layout), keys.ValueType, owned: false, out reason);
    }

    /// <summary>
    /// The item a `for` over a persistent collection reads at a position: an element, or a map's key in the trie's
    /// order. The collection never changes, so its version is always zero, as on the virtual machine.
    /// </summary>
    private bool TryEmitPersistentIterationItem(int index, int collectionDepth, string pinned, string slot,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        if (layout.IsPersistentList)
        {
            string address = DeclareAddress(index);
            _body.Append("    ").Append(address).Append(" = froglet_vector_at(").Append(pinned).Append(", &")
                .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(");");
            return TryPushStoredElement(index, collectionDepth, address, layout.Element!, out reason);
        }
        string entry = DeclareAddress(index);
        _body.Append("    ").Append(entry).Append(" = froglet_champ_entry_at(").Append(pinned).Append(", &")
            .Append(layout.DefinitionName).Append(", ").Append(slot).AppendLine(", status);");
        EmitStatusCheck();
        ForgetSlot(collectionDepth);
        return TryStore(index, collectionDepth, EntryKeyAt(entry, layout), layout.Keys!.KeyType, owned: false,
            out reason);
    }

    /// <summary><c>range(from, to)</c> of a SortedSet or a SortedMap: a PersistentList of its keys in that span.</summary>
    private bool TryEmitSortedRange(int index, FlowState state, int depth, int receiver, string tree,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        CValueModel.MapLayout keys = layout.Keys!;
        string keyList = FletTypeFacts.MakeListType(
            keys.TextKeys ? FletTypeFacts.String : keys.FloatKeys ? FletTypeFacts.Float : FletTypeFacts.Int);
        if (CValueModel.TryGetListElement(module, keyList) is not { } element)
        {
            reason = UnsupportedCollection($"range of a '{layout.TypeName}'");
            return false;
        }
        UseList(element);
        if (TrySortedKey(index, state, depth - 2, keys, out reason, "_from") is not { } from ||
            TrySortedKey(index, state, depth - 1, keys, out reason, "_to") is not { } to)
            return false;
        if (keys.FloatKeys)
        {
            // A NaN bound is no bound, and the virtual machine says so before it looks at the tree.
            _body.Append("    if (isnan(").Append(from).Append(") || isnan(").Append(to).AppendLine(")) {");
            _body.Append("        froglet_fail(status, \"FLET2508\", \"A ").Append(layout.Collection)
                .AppendLine(" range needs two bounds of its own key kind, all numbers or all Strings.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }
        string pinned = PinCell(index, tree, layout);
        return TryStoreOwnedCall(index, receiver,
            $"froglet_sorted_range({pinned}, &{layout.DefinitionName}, &{from}, &{to}, &{element.DefinitionName}, status)",
            out reason);
    }
}
