using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// SortedSet and SortedMap emitted natively: the B+tree of <c>froglet-rt-collections.h</c> behind every member
/// the standard library gives them, indexing and iteration in key order.
/// </summary>
/// <remarks>
/// A key is passed to the runtime by address, from a variable of the key's C type, so one runtime function serves
/// Int and String keys and clang folds the comparison once the definition is known. The tree takes its own count of
/// a String key it stores; the variable lends it for the call. A value given to <c>set</c> or an indexed store is
/// handed over with a count of its own.
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>The key at a stack depth in a variable, whose address the runtime reads it through.</summary>
    private string? TrySortedKey(int index, FlowState state, int depth, CValueModel.MapLayout keys,
        out FletCFallbackReason? reason, string suffix = "")
    {
        if (TryMapKey(state, depth, keys, out reason) is not { } key)
            return null;
        string variable = $"x{index}_key{suffix}";
        Declare(variable, keys.KeyCType, owned: false);
        _body.Append("    ").Append(variable).Append(" = ").Append(key).AppendLine(";");
        return variable;
    }

    /// <summary>A key read where it lies, boxed for a nullable result, or null when the pointer is NULL.</summary>
    private static string BoxedKeyAt(string pointer, CValueModel.MapLayout keys) => keys.TextKeys
        ? $"({pointer} != NULL ? *(FrogletValue *)(void *){pointer} : froglet_null())"
        : keys.FloatKeys
            ? $"({pointer} != NULL ? froglet_from_f64(*(double *)(void *){pointer}) : froglet_null())"
            : $"({pointer} != NULL ? froglet_from_i64(*(int64_t *)(void *){pointer}) : froglet_null())";

    /// <summary>
    /// NaN is not a sorted key: storing one fails as the virtual machine's TryAccept refuses it, with FLET2508 and the
    /// same message. Only a Float key can be NaN.
    /// </summary>
    private void EmitStorableKeyCheck(string key, CValueModel.CollectionLayout layout)
    {
        if (!layout.Keys!.FloatKeys)
            return;
        _body.Append("    if (isnan(").Append(key).AppendLine(")) {");
        _body.Append("        froglet_fail(status, \"FLET2508\", \"A ").Append(layout.Collection)
            .AppendLine(" orders numbers or Strings, one kind per collection, and cannot hold 'Float' NaN here.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    private static string KeyAt(string pointer, CValueModel.MapLayout keys) =>
        $"(*({keys.KeyCType} *)(void *)({pointer}))";

    private static string ValueAt(string pointer, CValueModel.MapLayout keys) =>
        $"(*({keys.ValueCType} *)(void *)({pointer}))";

    private bool TryEmitSortedProperty(int index, int receiver, string tree, string name,
        CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.MapLayout keys = layout.Keys!;
        if (name is not ("first" or "last"))
        {
            reason = UnsupportedCollection($"the {layout.Collection} property '{name}'");
            return false;
        }
        string cell = PinCell(index, tree, layout);
        EmitEmptyCheck($"froglet_sorted_count({cell})", $"{name} requires a non-empty {layout.Collection}.");
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_sorted_").Append(name).Append('(').Append(cell)
            .Append(", &").Append(layout.DefinitionName).AppendLine(");");
        ForgetSlot(receiver);
        return TryStore(index, receiver, KeyAt(address, keys), keys.KeyType, owned: false, out reason);
    }

    private bool TryEmitSortedMethod(int index, FlowState state, int depth, int receiver, string tree, string name,
        int arguments, CValueModel.CollectionLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        CValueModel.MapLayout keys = layout.Keys!;
        string definition = "&" + layout.DefinitionName;
        string cell = CellOf(tree, layout);
        switch (name, arguments, layout.IsSortedMap)
        {
            case ("add", 1, false):
            {
                if (TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
                    return false;
                EmitStorableKeyCheck(key, layout);
                string added = $"x{index}_added";
                Declare(added, "int", owned: false);
                _body.Append("    ").Append(added).Append(" = froglet_sorted_set_add(").Append(cell).Append(", ")
                    .Append(definition).Append(", &").Append(key).AppendLine(", status);");
                _body.Append("    if (").Append(added).Append(" < 0) goto ").Append(EpilogueLabel).AppendLine(";");
                ForgetSlot(receiver);
                if (IsDroppedResult(index))
                    return true;
                return TryStore(index, receiver, $"({added} > 0)", BooleanType, owned: false, out reason);
            }

            case ("contains", 1, false) or ("containsKey", 1, true):
            {
                if (TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
                    return false;
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"froglet_sorted_contains({cell}, {definition}, &{key})", BooleanType,
                    owned: false, out reason);
            }

            case ("remove", 1, _):
            {
                if (TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
                    return false;
                ForgetSlot(receiver);
                string remove = $"froglet_sorted_remove({cell}, {definition}, &{key})";
                if (IsDroppedResult(index))
                {
                    _body.Append("    (void)").Append(remove).AppendLine(";");
                    return true;
                }
                return TryStore(index, receiver, remove, BooleanType, owned: false, out reason);
            }

            case ("floor" or "ceiling", 1, _):
            {
                if (TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
                    return false;
                string address = DeclareAddress(index);
                // The virtual machine answers null for a NaN probe, which the order would place below every key.
                _body.Append("    ").Append(address).Append(" = ")
                    .Append(keys.FloatKeys ? $"isnan({key}) ? NULL : " : "").Append("froglet_sorted_").Append(name)
                    .Append('(').Append(cell).Append(", ").Append(definition).Append(", &").Append(key).AppendLine(");");
                ForgetSlot(receiver);
                return TryStore(index, receiver, BoxedKeyAt(address, keys), IlValueType.Dynamic, owned: false,
                    out reason);
            }

            case ("clear", 0, _):
                _body.Append("    froglet_sorted_clear(").Append(cell).Append(", ").Append(definition).AppendLine(");");
                return TryEmitVoidResult(index, receiver, out reason);

            case ("set", 2, true):
            {
                if (TrySortedKey(index, state, depth - 2, keys, out reason) is not { } key ||
                    TryMapValue(state, depth - 1, keys, out reason) is not { } value)
                    return false;
                EmitStorableKeyCheck(key, layout);
                string stored = EmitSortedStore(index, cell, definition, key, value, keys);
                ForgetSlot(receiver);
                if (IsDroppedResult(index))
                    return true;
                return TryStore(index, receiver, stored, keys.ValueType, owned: false, out reason);
            }

            case ("get", 1 or 2, true):
                return TryEmitKeyedGet(index, state, receiver, arguments, keys, "froglet_sorted_lookup", cell, definition,
                    address => ValueAt(address, keys), out reason);

            default:
                reason = UnsupportedCollection($"the {layout.Collection} method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    /// <summary>
    /// <c>get(key)</c> or <c>get(key, fallback)</c> on a keyed collection: <paramref name="find"/>, a C function of
    /// the cell, the definition and the key's address, answers the entry or NULL; <paramref name="valueAt"/> reads
    /// the value from that entry's address.
    /// </summary>
    private bool TryEmitKeyedGet(int index, FlowState state, int receiver, int arguments, CValueModel.MapLayout keys,
        string find, string cell, string definition, Func<string, string> valueAt, out FletCFallbackReason? reason)
    {
        if (TrySortedKey(index, state, receiver + 1, keys, out reason) is not { } key)
            return false;
        string fallback = "froglet_null()";
        if (arguments == 2)
        {
            if (!TryPeek(state, receiver + 2, out string? raw, out reason) ||
                !TryConvert(raw!, Effective(state, receiver + 2), IlValueType.Dynamic, out string? boxed, out reason))
                return false;
            fallback = boxed!;
        }
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = ").Append(find).Append('(').Append(cell).Append(", ")
            .Append(definition).Append(", &").Append(key).AppendLine(");");
        ForgetSlot(receiver);
        return TryStoreLookupResult(index, state, receiver, arguments, address, valueAt(address), keys, fallback,
            out reason);
    }

    /// <summary>
    /// The result of a keyed collection's <c>get</c>: the value found at <paramref name="address"/>, or the fallback.
    /// When the lowering typed it as the value type — a fallback of exactly that type — it stays that type; otherwise
    /// it is a dynamic value, null when there is no fallback.
    /// </summary>
    private bool TryStoreLookupResult(int index, FlowState state, int receiver, int arguments, string address,
        string stored, CValueModel.MapLayout keys, string boxedFallback, out FletCFallbackReason? reason)
    {
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (arguments == 2 && pushed == keys.ValueType && !IsDynamicValue(pushed) &&
            TryPeek(state, receiver + 2, out string? raw, out reason) &&
            TryConvert(raw!, Effective(state, receiver + 2), keys.ValueType, out string? typedFallback, out reason))
        {
            return TryStore(index, receiver, $"({address} != NULL ? {stored} : {typedFallback})", keys.ValueType,
                owned: false, out reason);
        }
        return TryStore(index, receiver, $"({address} != NULL ? {BoxedMapValue(stored, keys)} : {boxedFallback})",
            IlValueType.Dynamic, owned: false, out reason);
    }

    /// <summary>
    /// A SortedMap store: the value, with a count of its own if it holds one, handed to the tree, which moves the
    /// version. Returns the variable that holds the stored value, for an expression that uses it.
    /// </summary>
    private string EmitSortedStore(int index, string cell, string definition, string key, string value,
        CValueModel.MapLayout keys)
    {
        string variable = $"x{index}_value";
        Declare(variable, keys.ValueCType, owned: false);
        _body.Append("    ").Append(variable).Append(" = ")
            .Append(keys.CountedValues ? $"froglet_retain({value})" : value).AppendLine(";");
        _body.Append("    if (!froglet_sorted_map_set(").Append(cell).Append(", ").Append(definition).Append(", &")
            .Append(key).Append(", &").Append(variable).Append(", status)) goto ").Append(EpilogueLabel).AppendLine(";");
        return variable;
    }

    /// <summary>The value a SortedMap holds for a key, where it lies, or FLET2502 when the key is not there.</summary>
    private string EmitSortedRequiredLookup(int index, string cell, string definition, string key)
    {
        string address = DeclareAddress(index);
        _body.Append("    ").Append(address).Append(" = froglet_sorted_lookup(").Append(cell).Append(", ")
            .Append(definition).Append(", &").Append(key).AppendLine(");");
        _body.Append("    if (").Append(address).AppendLine(" == NULL) {");
        _body.AppendLine("        froglet_fail(status, FROGLET_MAP_MISSING_KEY, \"SortedMap does not contain the key.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return address;
    }

    private bool TryEmitSortedGetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        CValueModel.MapLayout keys = layout.Keys!;
        if (!TryPeek(state, depth - 2, out string? tree, out reason) ||
            TrySortedKey(index, state, depth - 1, keys, out reason) is not { } key)
            return false;
        string cell = PinCell(index, tree!, layout);
        string address = EmitSortedRequiredLookup(index, cell, "&" + layout.DefinitionName, key);
        ForgetSlot(depth - 2);
        return TryStore(index, depth - 2, ValueAt(address, keys), keys.ValueType, owned: false, out reason);
    }

    private bool TryEmitSortedSetIndex(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        CValueModel.MapLayout keys = layout.Keys!;
        if (!TryPeek(state, depth - 3, out string? tree, out reason) ||
            TrySortedKey(index, state, depth - 2, keys, out reason) is not { } key ||
            TryMapValue(state, depth - 1, keys, out reason) is not { } value)
            return false;
        EmitStorableKeyCheck(key, layout);
        string stored = EmitSortedStore(index, CellOf(tree!, layout), "&" + layout.DefinitionName, key, value, keys);
        ForgetSlot(depth - 3);
        return TryStore(index, depth - 3, stored, keys.ValueType, owned: false, out reason);
    }

    /// <summary><c>map[key] += v</c>: the map and the key captured now, the key looked up again where it is read.</summary>
    private sealed record SortedReference(string List, string Key, CValueModel.CollectionLayout Layout, int? LoanRoot)
        : IndexReference(List, Key, SortedReferenceElement, LoanRoot);

    private static readonly CValueModel.ListElement SortedReferenceElement = new("void", -1, string.Empty, IlValueType.Void);

    private bool TryEmitSortedReference(int index, FlowState state, int depth, CValueModel.CollectionLayout layout,
        out FletCFallbackReason? reason)
    {
        CValueModel.MapLayout keys = layout.Keys!;
        if (!TryPeek(state, depth - 2, out string? tree, out reason) ||
            TryMapKey(state, depth - 1, keys, out reason) is not { } key)
            return false;
        string treeVariable = $"x{index}_list";
        string keyVariable = $"x{index}_ref_key";
        bool lent = IsBorrowed(depth - 2);
        int? loanRoot = lent && _loanRoots.TryGetValue(depth - 2, out int root) ? root : null;
        Declare(treeVariable, "FrogletValue", owned: !lent);
        if (lent)
            _body.Append("    ").Append(treeVariable).Append(" = ").Append(tree).AppendLine(";");
        else
            _body.Append("    froglet_move(&").Append(treeVariable).Append(", froglet_take(&").Append(tree).AppendLine("));");
        // A String key is kept with a count of its own until the store, as the reference value keeps it.
        Declare(keyVariable, keys.KeyCType, owned: keys.KeyCType == "FrogletValue");
        if (keys.KeyCType == "FrogletValue")
            _body.Append("    froglet_assign(&").Append(keyVariable).Append(", ").Append(key).AppendLine(");");
        else
            _body.Append("    ").Append(keyVariable).Append(" = ").Append(key).AppendLine(";");
        ForgetSlot(depth - 2);
        _virtualReferences[depth - 2] = new SortedReference(treeVariable, keyVariable, layout, loanRoot);
        return true;
    }

    private bool TryEmitSortedReferenceLoad(int index, int depth, SortedReference reference,
        out FletCFallbackReason? reason)
    {
        string cell = PinCell(index, reference.List, reference.Layout);
        string address = EmitSortedRequiredLookup(index, cell, "&" + reference.Layout.DefinitionName, reference.Key);
        _virtualReferences.Remove(depth - 1);
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, ValueAt(address, reference.Layout.Keys!), reference.Layout.Keys!.ValueType,
            owned: false, out reason);
    }

    private bool TryEmitSortedReferenceStore(int index, Instruction instruction, FlowState state, int depth,
        SortedReference reference, out FletCFallbackReason? reason)
    {
        CValueModel.MapLayout keys = reference.Layout.Keys!;
        if (TryMapValue(state, depth - 1, keys, out reason) is not { } value)
            return false;
        // `map[key] = value` arrives here as a reference store, with no lookup before it.
        EmitStorableKeyCheck(reference.Key, reference.Layout);
        string stored = EmitSortedStore(index, CellOf(reference.List, reference.Layout),
            "&" + reference.Layout.DefinitionName, reference.Key, value, keys);
        _virtualReferences.Remove(depth - 2);
        ForgetSlot(depth - 2);
        if (instruction.OpCode == OpCode.StoreReferenceDiscard)
            return true;
        return TryStore(index, depth - 2, stored, keys.ValueType, owned: false, out reason);
    }
}
