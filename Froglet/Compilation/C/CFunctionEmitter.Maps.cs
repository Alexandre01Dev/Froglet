using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Maps: literals and construction, indexing, indexed assignment, the members the standard library gives
/// <c>Map</c>, and <c>for (key in map)</c>. The runtime half is the map section of <c>froglet-rt-text.h</c>.
/// </summary>
/// <remarks>
/// Every rule a program can observe is the virtual machine's: a missing key read with <c>m[k]</c> is FLET2502,
/// <c>get</c> answers null or the fallback instead, every store moves the version and iteration compares it
/// (FLET2504), a removal moves it only when the key was there and a clear only when the map was not empty. A
/// key or a value of a type the runtime does not hold refuses the function, and so does a value whose type is
/// only known at runtime: the virtual machine stores whatever it is given, so a checked store would fail where
/// it succeeds.
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>An index reference into a map: the map and the key it captured, as variables.</summary>
    private sealed record MapReference(string Map, string Key, CValueModel.MapLayout Layout, int? Root,
        int? MapLocal, int? KeyLocal)
        : IndexReference(Map, Key, MapReferenceElement, Root);

    /// <summary>What a map reference reports as its element to the list code, which never reads it.</summary>
    private static readonly CValueModel.ListElement MapReferenceElement =
        new("void", -1, string.Empty, IlValueType.Void);

    private static FletCFallbackReason UnsupportedMap(string where) => new(
        "FLETC1512",
        $"The C backend does not emit {where}: its maps store keys and values by their declared type, so a map " +
        "of one type cannot be read as a map of another.");

    private bool TryGetMapAt(FlowState state, int depth, out CValueModel.MapLayout? layout)
    {
        layout = depth >= 0 && depth < state.Stack.Count
            ? CValueModel.TryGetMapLayout(module, Effective(state, depth).DynamicTypeName)
            : null;
        if (layout is null)
            return false;
        UseMap(layout);
        return true;
    }

    private void UseMap(CValueModel.MapLayout layout) =>
        _unitDefinitions.TryAdd(layout.DefinitionName, CValueModel.RenderMapDefinition(layout));

    private static string MapOf(string map) => $"froglet_as_map({map})";

    private static string Entries(string map, CValueModel.MapLayout layout) =>
        $"(({layout.EntryName} *)froglet_as_map({map})->entries)";

    /// <summary>A lookup's call; under hooks it can fail, and EmitFind checks the status after it.</summary>
    private string FindCall(string map, CValueModel.MapLayout layout, string key) => HooksKeys(layout)
        ? $"froglet_map_find_any_hooked({MapOf(map)}, &{layout.DefinitionName}, {key}, status)"
        : $"froglet_map_find_{layout.KeySuffix}({MapOf(map)}, &{layout.DefinitionName}, {key})";

    private string StoreSlotCall(string map, CValueModel.MapLayout layout, string key) =>
        $"froglet_map_store_slot_{(HooksKeys(layout) ? "any_hooked" : layout.KeySuffix)}({MapOf(map)}, " +
        $"&{layout.DefinitionName}, {key}, status)";

    /// <summary>
    /// A key in the map's own representation, or null with a reason: an Int for an Int key, a String for a
    /// String one. A key of any other static type is refused — an Any key, or a Float looked up in a map of
    /// Ints, would need the virtual machine's cross-kind numeric equality at runtime.
    /// </summary>
    private string? TryMapKey(FlowState state, int depth, CValueModel.MapLayout layout, out FletCFallbackReason? reason,
        bool store = false)
    {
        if (!TryPeek(state, depth, out string? key, out reason))
            return null;
        IlValueType type = Effective(state, depth);
        string? cType = CValueModel.TryGetCType(module, type);
        if (layout.AnyKeys)
        {
            if (HooksKeys(layout) && RefuseHookedKey(type) is { } hooked)
            {
                reason = hooked;
                return null;
            }
            // A key of any kind, as a dynamic value: FletValue's equality decides, 1 and 1.0 included.
            if (!store || !CanReachMap(type))
                return TryConvert(key!, type, IlValueType.Dynamic, out string? boxed, out reason) ? boxed : null;
            reason = UnsupportedMap($"a '{type.DisplayName}' key stored in a map: one that could hold a map would " +
                "let a map reach itself, which the native counts cannot free");
            return null;
        }
        if (layout.TextKeys && type.IsString)
            return key;
        // A String a contract typed — a record's String field, a narrowed String?, or Any — is read out with its kind
        // checked into a variable so the check is honoured before the probe.
        if (layout.TextKeys && cType == "FrogletValue")
        {
            if (!TryConvert(key!, type, IlValueType.String, out string? text, out reason))
                return null;
            string variable = $"flet_key{_keyConversions++}";
            Declare(variable, "FrogletValue", owned: false);
            _body.Append("    ").Append(variable).Append(" = ").Append(text).AppendLine(";");
            EmitStatusCheck();
            return variable;
        }
        // A Float key (a sorted collection's) is a double; an Int or an exact width widens to one, as everywhere a
        // Float-typed slot receives a number natively.
        if (layout.FloatKeys)
        {
            if (cType == "double")
                return key;
            if (cType == "int64_t" || CValueModel.WidenedCType(cType) is "double" or "int64_t")
                return $"((double)({key}))";
            reason = UnsupportedMap($"a '{type.DisplayName}' key for a '{layout.DisplayName}'");
            return null;
        }
        if (!layout.TextKeys && cType == "int64_t")
            return key;
        if (!layout.TextKeys && CValueModel.WidenedCType(cType) == "int64_t")
            return $"((int64_t)({key}))";
        reason = UnsupportedMap($"a '{type.DisplayName}' key for a '{layout.DisplayName}'");
        return null;
    }

    /// <summary>
    /// Whether a value of this static type could, at runtime, be or hold a map. A map's count is exact only
    /// because no map can reach itself, and a map of dynamic keys or values is the one place a map could be
    /// stored where it reaches itself — directly, or through an Any field of a record — so a store of such a
    /// value is refused. Strings, scalars, lists (whose elements are scalars or records of them) and records
    /// whose fields all reach no map cannot.
    /// </summary>
    private int _keyConversions;

    /// <summary>The C name of the slot at a depth, which an earlier peek of it already declared.</summary>
    private string PeekName(FlowState state, int depth) => TryPeek(state, depth, out string? name, out _) ? name! : "0";

    private bool CanReachMap(IlValueType type, int depth = 0)
    {
        // native-objects: with the object model, a map that can be on a cycle is marked and traced by the cycle
        // collector, which frees one that reaches itself; display shows it as the virtual machine does.
        if (objects is not null)
            return false;
        if (depth > 8)
            return true;
        if (type.IsString || type.IsBoolean || type.IsNumeric || type.IsNull)
            return false;
        string? cType = CValueModel.TryGetCType(module, type);
        if (cType is not null && cType != "FrogletValue" && !CValueModel.IsSumCType(cType))
            return false;
        string? name = type.DynamicTypeName;
        if (name is null)
            return true;
        if (CValueModel.TryGetListElement(module, name) is not null)
            return false;
        if (CValueModel.TryResolveRecordId(module, name.TrimEnd('?'), out int record))
        {
            foreach (FletRecordFieldDefinition field in module.Records[record].Fields)
            {
                if (CanReachMap(IlValueType.FromDynamic(field.RuntimeTypeName ?? field.TypeName), depth + 1))
                    return true;
            }
            return false;
        }
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(name);
        return resolved.Shape switch
        {
            FletRuntimeTypeCheck.Kind.Number or FletRuntimeTypeCheck.Kind.Numeric => false,
            FletRuntimeTypeCheck.Kind.ExactKind => resolved.ValueKind is not
                (FletValueKind.Bool or FletValueKind.Integer or FletValueKind.Float or FletValueKind.String),
            _ => true
        };
    }

    /// <summary>A value in the map's representation, or null: only a conversion that cannot fail is accepted.</summary>
    private string? TryMapValue(FlowState state, int depth, CValueModel.MapLayout layout, out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType source = Effective(state, depth);
        if (layout.AnyValues && CanReachMap(source))
        {
            reason = UnsupportedMap($"a '{source.DisplayName}' stored in a map: a value that could hold a map would let " +
                "a map reach itself, which the native counts cannot free");
            return null;
        }
        if (ConversionCanFail(source, layout.ValueType))
        {
            if (layout.ValueType.IsString && CValueModel.TryGetCType(module, source) == "FrogletValue")
            {
                if (!TryPeek(state, depth, out string? dynamicText, out reason))
                    return null;
                _body.Append("    if (").Append(dynamicText).AppendLine(".kind != FROGLET_STRING) {");
                _body.AppendLine("        froglet_fail(status, \"FLET2005\", \"Map value expects 'String'.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                return dynamicText;
            }
            reason = UnsupportedMap($"storing a '{source.DisplayName}' into a '{layout.DisplayName}'");
            return null;
        }
        if (!TryPeek(state, depth, out string? raw, out reason))
            return null;
        return TryConvert(raw!, source, layout.ValueType, out string? value, out reason) ? value : null;
    }

    /// <summary>Writes a value into the entry at slot <paramref name="slot"/>, counted when it is a string.</summary>
    private void EmitMapValueWrite(string map, CValueModel.MapLayout layout, string slot, string value)
    {
        string target = $"{Entries(map, layout)}[{slot}].value";
        if (layout.CountedValues)
            _body.Append("    froglet_assign(&").Append(target).Append(", ").Append(value).AppendLine(");");
        else
            _body.Append("    ").Append(target).Append(" = ").Append(value).AppendLine(";");
        _body.Append("    froglet_map_touch(").Append(MapOf(map)).AppendLine(");");
    }

    /// <summary>
    /// Finds a key that must be there, failing with FLET2502 as `m[k]` does on the virtual machine. A lookup
    /// this straight-line code already made for the same map and key is reused rather than repeated.
    /// </summary>
    private string EmitRequiredFind(int index, string map, CValueModel.MapLayout layout, string key,
        int? mapLocal = null, int? keyLocal = null)
    {
        string slot = RememberedLookup(mapLocal, keyLocal) ?? EmitFind(index, map, layout, key);
        RememberLookup(mapLocal, keyLocal, slot);
        _body.Append("    if (").Append(slot).AppendLine(" < 0) {");
        _body.AppendLine("        froglet_fail(status, FROGLET_MAP_MISSING_KEY, \"Map does not contain the key.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return slot;
    }

    private string EmitFind(int index, string map, CValueModel.MapLayout layout, string key)
    {
        string slot = $"g{index}";
        Declare(slot, "int64_t", owned: false);
        _body.Append("    ").Append(slot).Append(" = ").Append(FindCall(map, layout, key)).AppendLine(";");
        if (HooksKeys(layout))
            EmitStatusCheck();
        return slot;
    }

    /// <summary>
    /// The slot a store writes: a remembered lookup's when there is one — inserting only if it found nothing —
    /// or a probe of its own. Either way it is the one lookup remembered afterwards, since an insertion may
    /// have moved every entry.
    /// </summary>
    private string EmitStoreSlot(int index, string map, CValueModel.MapLayout layout, string key, int? mapLocal,
        int? keyLocal)
    {
        string? remembered = RememberedLookup(mapLocal, keyLocal);
        string slot;
        if (remembered is not null)
        {
            slot = remembered;
            _body.Append("    if (").Append(slot).AppendLine(" < 0) {");
            _body.Append("        ").Append(slot).Append(" = ").Append(StoreSlotCall(map, layout, key)).AppendLine(";");
            _body.Append("        if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }
        else
        {
            slot = EmitStoreSlot($"g{index}", map, layout, key);
        }
        _mapLookups.Clear();
        RememberLookup(mapLocal, keyLocal, slot);
        return slot;
    }

    private string EmitStoreSlot(string slot, string map, CValueModel.MapLayout layout, string key)
    {
        Declare(slot, "int64_t", owned: false);
        _body.Append("    ").Append(slot).Append(" = ").Append(StoreSlotCall(map, layout, key)).AppendLine(";");
        EmitStatusCheck();
        return slot;
    }

    private bool? TryEmitMapOrSliceInstruction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        switch (instruction.OpCode)
        {
            case OpCode.CreateMap:
                return TryEmitCreateMap(index, instruction, state, depth, out reason);

            case OpCode.GetIndex when TryGetMapAt(state, depth - 2, out CValueModel.MapLayout? layout):
            {
                if (!TryPeek(state, depth - 2, out string? map, out reason) ||
                    TryMapKey(state, depth - 1, layout!, out reason) is not { } key)
                    return false;
                string slot = EmitRequiredFind(index, map!, layout!, key, OriginOf(depth - 2), OriginOf(depth - 1));
                ForgetSlot(depth - 2);
                return TryStore(index, depth - 2, $"{Entries(map!, layout!)}[{slot}].value", layout!.ValueType,
                    owned: false, out reason);
            }

            case OpCode.SetIndex when TryGetMapAt(state, depth - 3, out CValueModel.MapLayout? layout):
            {
                if (!TryPeek(state, depth - 3, out string? map, out reason) ||
                    TryMapKey(state, depth - 2, layout!, out reason, store: true) is not { } key ||
                    TryMapValue(state, depth - 1, layout!, out reason) is not { } value)
                    return false;
                string slot = EmitStoreSlot(index, map!, layout!, key, OriginOf(depth - 3), OriginOf(depth - 2));
                EmitMapValueWrite(map!, layout!, slot, value);
                // SetIndex leaves the assigned value on the stack.
                ForgetSlot(depth - 3);
                return TryStore(index, depth - 3, $"{Entries(map!, layout!)}[{slot}].value", layout!.ValueType,
                    owned: false, out reason);
            }

            case OpCode.CreateIndexReference when TryGetMapAt(state, depth - 2, out CValueModel.MapLayout? layout):
                return TryEmitMapReference(index, state, depth, layout!, out reason);

            case OpCode.LoadReference when _virtualReferences.TryGetValue(depth - 1, out IndexReference? loaded) &&
                                           loaded is MapReference mapLoaded:
            {
                string slot = EmitRequiredFind(index, mapLoaded.Map, mapLoaded.Layout, mapLoaded.Key,
                    mapLoaded.MapLocal, mapLoaded.KeyLocal);
                _virtualReferences.Remove(depth - 1);
                ForgetSlot(depth - 1);
                return TryStore(index, depth - 1, $"{Entries(mapLoaded.Map, mapLoaded.Layout)}[{slot}].value",
                    mapLoaded.Layout.ValueType, owned: false, out reason);
            }

            case OpCode.StoreReference or OpCode.StoreReferenceDiscard
                when _virtualReferences.TryGetValue(depth - 2, out IndexReference? stored) && stored is MapReference mapStored:
            {
                if (TryMapValue(state, depth - 1, mapStored.Layout, out reason) is not { } value)
                    return false;
                string slot = EmitStoreSlot(index, mapStored.Map, mapStored.Layout, mapStored.Key,
                    mapStored.MapLocal, mapStored.KeyLocal);
                EmitMapValueWrite(mapStored.Map, mapStored.Layout, slot, value);
                _virtualReferences.Remove(depth - 2);
                ForgetSlot(depth - 2);
                if (instruction.OpCode == OpCode.StoreReferenceDiscard)
                    return true;
                return TryStore(index, depth - 2, $"{Entries(mapStored.Map, mapStored.Layout)}[{slot}].value",
                    mapStored.Layout.ValueType, owned: false, out reason);
            }

            case OpCode.GetIterationVersion when TryGetMapAt(state, depth - 1, out CValueModel.MapLayout? _):
            case OpCode.GetIterationCount when TryGetMapAt(state, depth - 2, out CValueModel.MapLayout? _):
            case OpCode.GetIterationItem when TryGetMapAt(state, depth - 3, out CValueModel.MapLayout? _):
            case OpCode.GetIterationValue when TryGetMapAt(state, depth - 3, out CValueModel.MapLayout? _):
                return TryEmitMapIteration(index, instruction, state, depth, out reason);

            case OpCode.GetNativeProperty when TryGetMapAt(state, depth - 1, out CValueModel.MapLayout? _):
            {
                if (MemberName(instruction) != "length")
                {
                    reason = UnsupportedMap($"the Map property '{MemberName(instruction)}'");
                    return false;
                }
                if (!TryPeek(state, depth - 1, out string? map, out reason))
                    return false;
                ForgetSlot(depth - 1);
                return TryStore(index, depth - 1, $"{MapOf(map!)}->count", IntegerType, owned: false, out reason);
            }

            case OpCode.CallNativeMethod when TryGetMapAt(state, depth - instruction.Operand2 - 1,
                out CValueModel.MapLayout? layout):
                return TryEmitMapMethod(index, instruction, state, depth, layout!, out reason);

            case OpCode.SliceList:
                return TryEmitSlice(index, state, depth, out reason);

            default:
                return null;
        }
    }

    /// <summary>
    /// A map literal, and <c>Map&lt;K, V&gt;()</c>, which compiles to an empty one. It is born a bare
    /// <c>Map</c> and typed by the check that follows, so the layout is read from there and the check is
    /// satisfied by construction. Without a check, a map handed straight to a typed field, parameter, record
    /// field or result is built in that one's layout (<see cref="TryGetConsumerMapType"/>). The entries are
    /// stored in order, each moving the version, as FletMap's constructor does: a repeated key keeps its first
    /// position and its last value.
    /// </summary>
    private bool TryEmitCreateMap(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int entries = instruction.Operand;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        CValueModel.MapLayout? layout = CValueModel.TryGetMapLayout(module, pushed.DynamicTypeName);
        bool fusesCheck = false;
        if (index + 1 < typed.EndPoint && !_labels.Contains(index + 1) &&
            module.Instructions[index + 1] is { OpCode: OpCode.CheckType } check &&
            module.Constants[check.Operand].Kind == FletValueKind.String &&
            CValueModel.TryGetMapLayout(module, module.Constants[check.Operand].AsString()) is { } checkedLayout &&
            (layout is null || pushed.DynamicTypeName == FletTypeFacts.Map ||
             layout.DefinitionName == checkedLayout.DefinitionName))
        {
            layout = checkedLayout;
            fusesCheck = true;
        }
        IlValueType? consumedAs = null;
        if (!fusesCheck && (layout is null || pushed.DynamicTypeName == FletTypeFacts.Map) &&
            TryGetConsumerMapType(index, state, depth - entries * 2) is { } consumer &&
            CValueModel.TryGetMapLayout(module, consumer.DynamicTypeName) is { } consumerLayout)
        {
            layout = consumerLayout;
            consumedAs = consumer;
        }
        if (layout is null)
        {
            reason = UnsupportedMap($"a map of type '{pushed.DisplayName}'");
            return false;
        }
        UseMap(layout);

        int resultDepth = depth - entries * 2;
        string[] keys = new string[entries];
        string[] values = new string[entries];
        for (int entry = 0; entry < entries; entry++)
        {
            if (TryMapKey(state, resultDepth + entry * 2, layout, out reason, store: true) is not { } key ||
                TryMapValue(state, resultDepth + entry * 2 + 1, layout, out reason) is not { } value)
                return false;
            keys[entry] = key;
            values[entry] = value;
        }

        // Built in a scratch slot: its depth is the first key's, which the stores below still read.
        string scratch = Scratch(resultDepth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_map_new(&").Append(layout.DefinitionName)
            .AppendLine(", status));");
        EmitStatusCheck();
        // native-objects: a map that can be on a reference cycle carries the mark the collector looks for.
        string? madeAs = fusesCheck ? MemberName(module.Instructions[index + 1])
            : consumedAs?.DynamicTypeName ?? pushed.DynamicTypeName;
        if (madeAs is not null && objects?.IsCyclicType(madeAs) == true)
            _body.Append("    ").Append(scratch).AppendLine(".auxiliary = FROGLET_AUX_CYCLIC;");
        for (int entry = 0; entry < entries; entry++)
        {
            string slot = EmitStoreSlot($"g{index}_{entry}", scratch, layout, keys[entry]);
            EmitMapValueWrite(scratch, layout, slot, values[entry]);
        }

        ForgetSlot(resultDepth);
        if (consumedAs is { } typedMap)
        {
            // The slot holds the map in its consumer's layout, which the bare `Map` the lowering pushed is not.
            if (!TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason))
                return false;
            _scalarSlots[resultDepth] = typedMap;
            return true;
        }
        if (!fusesCheck)
            return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
        _fused.Add(index + 1);
        return TryStoreOwnedFromScratch(index + 1, resultDepth, scratch, out reason);
    }

    /// <summary>
    /// The typed map a new map is handed to without a check: the field of <c>this.counts = Map&lt;Int, Int&gt;()</c>,
    /// a parameter, a record's field, the function's result. The virtual machine checks a map there by its kind
    /// alone, so it takes the bare <c>Map</c> the map is born as; natively a typed slot holds only its own layout,
    /// and that bare map failed the field's check (FLET2403) or was refused (FLETC1512). Only loads may come between
    /// the two (the arguments after it), no jump lands there, and a field store's value is dropped right after, so
    /// nothing else holds the new map and no map is read as two layouts. Null when the consumer is anything else,
    /// or takes the bare <c>Map</c>.
    /// </summary>
    private IlValueType? TryGetConsumerMapType(int index, FlowState state, int resultDepth)
    {
        int at = index + 1;
        while (at < typed.EndPoint && !_labels.Contains(at) &&
               module.Instructions[at].OpCode is OpCode.LoadConstant or OpCode.LoadLocal or OpCode.LoadGlobal)
            at++;
        if (at >= typed.EndPoint || _labels.Contains(at))
            return null;
        // How many values the consumer takes above the new map: the loads between the two.
        int above = at - index - 1;
        Instruction consumer = module.Instructions[at];
        IlValueType? wanted = consumer.OpCode switch
        {
            // `this.counts = v` as a statement: a reference to the field, then the store that drops the value.
            OpCode.StoreReferenceDiscard when above == 0 &&
                _fieldReferences.TryGetValue(resultDepth - 1, out FieldReference? field) => field.FieldType,
            OpCode.SetObjectField or OpCode.InitializeObjectField when above == 0 && DroppedAfter(at) &&
                (uint)consumer.Operand2 < (uint)module.Classes.Count &&
                (uint)consumer.Operand < (uint)module.Classes[consumer.Operand2].Fields.Count =>
                FieldIlType(module.Classes[consumer.Operand2].Fields[consumer.Operand]),
            OpCode.CallFlet when calleeParameters(consumer.Operand) is { } parameters && above < parameters.Length =>
                parameters[parameters.Length - 1 - above],
            OpCode.MakeRecord when (uint)consumer.Operand < (uint)module.Records.Count &&
                module.Records[consumer.Operand].Fields.Count == consumer.Operand2 && above < consumer.Operand2 =>
                RecordFieldIlType(module.Records[consumer.Operand].Fields[consumer.Operand2 - 1 - above]),
            OpCode.CallNativeMethod when above == 0 && consumer.Operand2 == 1 && resultDepth >= 1 &&
                MemberName(consumer) == "add" &&
                CValueModel.TryGetListElement(module, Effective(state, resultDepth - 1).DynamicTypeName) is { } addElem =>
                addElem.ElementType,
            OpCode.SetIndex when above == 0 && resultDepth >= 2 &&
                CValueModel.TryGetListElement(module, Effective(state, resultDepth - 2).DynamicTypeName) is { } idxElem =>
                idxElem.ElementType,
            OpCode.SetIndex when above == 0 && resultDepth >= 2 &&
                CValueModel.TryGetMapLayout(module, Effective(state, resultDepth - 2).DynamicTypeName) is { } mapElem =>
                mapElem.ValueType,
            OpCode.StoreLocal when above == 0 && (uint)consumer.Operand < (uint)typed.LocalTypes.Length =>
                typed.LocalTypes[consumer.Operand],
            OpCode.Return when above == 0 && !typed.ReturnType.IsVoid => typed.ReturnType,
            _ => null
        };
        // A `Map<K, V>?` slot is left as it was: only a typed map that cannot be null is built for.
        return wanted is { DynamicTypeName: { Length: > 0 } name } type && name != FletTypeFacts.Map &&
            !name.EndsWith('?')
            ? type
            : null;
    }

    /// <summary>Whether the value an instruction leaves is popped by the next one, with no jump landing between.</summary>
    private bool DroppedAfter(int at) =>
        at + 1 < typed.EndPoint && !_labels.Contains(at + 1) && module.Instructions[at + 1].OpCode == OpCode.Pop;

    private static IlValueType RecordFieldIlType(FletRecordFieldDefinition field) =>
        IlValueType.FromDynamic(field.RuntimeTypeName ?? field.TypeName ?? FletTypeFacts.Any);

    /// <summary>
    /// <c>m[k]</c> as the target of an assignment: the map and the key are captured in variables until the
    /// store a few instructions on. A String key is counted there, so the key the store uses is the key the
    /// reference was made with whatever happens to the slot it came from.
    /// </summary>
    private bool TryEmitMapReference(int index, FlowState state, int depth, CValueModel.MapLayout layout,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 2, out string? map, out reason) ||
            TryMapKey(state, depth - 1, layout, out reason, store: true) is not { } key)
            return false;

        string mapVariable = $"x{index}_list";
        string keyVariable = $"x{index}_key";
        bool lent = IsBorrowed(depth - 2);
        int? loanRoot = lent && _loanRoots.TryGetValue(depth - 2, out int root) ? root : null;
        Declare(mapVariable, "FrogletValue", owned: !lent);
        if (lent)
            _body.Append("    ").Append(mapVariable).Append(" = ").Append(map).AppendLine(";");
        else
            _body.Append("    froglet_move(&").Append(mapVariable).Append(", froglet_take(&").Append(map).AppendLine("));");

        Declare(keyVariable, layout.KeyCType, owned: layout.KeyCType == "FrogletValue");
        if (layout.KeyCType == "FrogletValue")
            _body.Append("    froglet_assign(&").Append(keyVariable).Append(", ").Append(key).AppendLine(");");
        else
            _body.Append("    ").Append(keyVariable).Append(" = ").Append(key).AppendLine(";");

        ForgetSlot(depth - 2);
        _virtualReferences[depth - 2] = new MapReference(mapVariable, keyVariable, layout, loanRoot,
            OriginOf(depth - 2), OriginOf(depth - 1));
        return true;
    }

    private bool TryEmitMapIteration(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        int operands = instruction.OpCode switch
        {
            OpCode.GetIterationVersion => 1,
            OpCode.GetIterationCount => 2,
            _ => 3
        };
        int mapDepth = depth - operands;
        TryGetMapAt(state, mapDepth, out CValueModel.MapLayout? layout);
        if (!TryPeek(state, mapDepth, out string? map, out reason))
            return false;

        if (instruction.OpCode == OpCode.GetIterationVersion)
        {
            ForgetSlot(mapDepth);
            return TryStore(index, mapDepth, $"(int64_t){MapOf(map!)}->version", IntegerType, owned: false, out reason);
        }

        // Count and item both check the version taken when the loop started: FLET2504 on a changed map.
        if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t" ||
            !TryPeek(state, depth - 1, out string? version, out reason))
        {
            reason ??= UnsupportedMap("an iteration version that is not an Int");
            return false;
        }
        _body.Append("    if ((int64_t)").Append(MapOf(map!)).Append("->version != ").Append(version).AppendLine(") {");
        _body.AppendLine("        froglet_fail(status, FROGLET_LIST_MODIFIED, \"A collection cannot be modified while it is being iterated.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");

        if (instruction.OpCode == OpCode.GetIterationCount)
        {
            ForgetSlot(mapDepth);
            return TryStore(index, mapDepth, $"{MapOf(map!)}->count", IntegerType, owned: false, out reason);
        }

        if (CValueModel.TryGetCType(module, Effective(state, depth - 2)) != "int64_t" ||
            !TryPeek(state, depth - 2, out string? position, out reason))
        {
            reason ??= UnsupportedMap("an iteration index that is not an Int");
            return false;
        }
        string slot = $"g{index}";
        Declare(slot, "int64_t", owned: false);
        _body.Append("    ").Append(slot).Append(" = froglet_list_slot_counted(").Append(MapOf(map!)).Append("->count, ")
            .Append(position).AppendLine(", FROGLET_ITERATION_INDEX, \"Collection bytecode contains an invalid iteration index.\", status);");
        EmitStatusCheck();
        _body.Append("    ").Append(slot).Append(" = froglet_map_iteration_slot(").Append(MapOf(map!)).Append(", ")
            .Append(slot).AppendLine(");");
        ForgetSlot(mapDepth);
        // for (key, value in map): the value of the entry at the same position, read in place.
        if (instruction.OpCode == OpCode.GetIterationValue)
        {
            return TryStore(index, mapDepth, $"{Entries(map!, layout!)}[{slot}].value", layout!.ValueType,
                owned: false, out reason);
        }
        return TryStore(index, mapDepth, $"{Entries(map!, layout!)}[{slot}].key", layout!.KeyType, owned: false,
            out reason);
    }

    /// <summary>A map value boxed as the dynamic value `get` answers with, counted when it is a string.</summary>
    private static string BoxedMapValue(string entry, CValueModel.MapLayout layout) => layout.ValueCType switch
    {
        "int64_t" => $"froglet_from_i64({entry})",
        "double" => $"froglet_from_f64({entry})",
        "bool" => $"froglet_from_bool({entry})",
        _ => entry
    };

    private bool TryEmitMapMethod(int index, Instruction instruction, FlowState state, int depth,
        CValueModel.MapLayout layout, out FletCFallbackReason? reason)
    {
        string name = MemberName(instruction);
        int arguments = instruction.Operand2;
        int receiver = depth - arguments - 1;
        if (!TryPeek(state, receiver, out string? map, out reason))
            return false;

        switch (name, arguments)
        {
            case ("containsKey", 1):
            {
                if (TryMapKey(state, depth - 1, layout, out reason) is not { } key)
                    return false;
                string slot = RememberedLookupAt(receiver, depth - 1) ?? EmitFind(index, map!, layout, key);
                RememberLookupAt(receiver, depth - 1, slot);
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"({slot} >= 0)", BooleanType, owned: false, out reason);
            }

            case ("get", 1 or 2):
            {
                if (TryMapKey(state, receiver + 1, layout, out reason) is not { } key)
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
                string slot = RememberedLookupAt(receiver, receiver + 1) ?? EmitFind(index, map!, layout, key);
                RememberLookupAt(receiver, receiver + 1, slot);
                // A fallback of exactly the value type keeps the result that type, as the lowering typed it: the
                // count `counts[word] = counts.get(word, 0) + 1` adds to is an int64_t, not a box.
                if (arguments == 2 && TryGetPushedType(index, out IlValueType pushed, out _) && pushed == layout.ValueType &&
                    !IsDynamicValue(pushed) &&
                    TryConvert(PeekName(state, receiver + 2), Effective(state, receiver + 2), layout.ValueType,
                        out string? typedFallback, out _))
                {
                    ForgetSlot(receiver);
                    return TryStore(index, receiver,
                        $"({slot} >= 0 ? {Entries(map!, layout)}[{slot}].value : {typedFallback})", layout.ValueType,
                        owned: false, out reason);
                }
                string found = BoxedMapValue($"{Entries(map!, layout)}[{slot}].value", layout);
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"({slot} >= 0 ? {found} : {fallback})", IlValueType.Dynamic,
                    owned: false, out reason);
            }

            case ("set", 2):
            {
                if (TryMapKey(state, receiver + 1, layout, out reason, store: true) is not { } key ||
                    TryMapValue(state, receiver + 2, layout, out reason) is not { } value)
                    return false;
                string slot = EmitStoreSlot(index, map!, layout, key, OriginOf(receiver), OriginOf(receiver + 1));
                EmitMapValueWrite(map!, layout, slot, value);
                ForgetSlot(receiver);
                return TryStore(index, receiver,
                    BoxedMapValue($"{Entries(map!, layout)}[{slot}].value", layout), IlValueType.Dynamic,
                    owned: false, out reason);
            }

            case ("remove", 1):
            {
                if (HooksKeys(layout))
                {
                    // After a removal, FletOrderedTable and this map reuse freed slots differently, so they would
                    // visit keys with one hash — and run their `equals` hooks — in different orders.
                    reason = HookedKeyRefusal("for a removal: after one, the virtual machine's table and the " +
                        "native one would run the hooks of keys with one hash in different orders");
                    return false;
                }
                if (TryMapKey(state, depth - 1, layout, out reason) is not { } key)
                    return false;
                _mapLookups.Clear();
                ForgetSlot(receiver);
                string remove = $"froglet_map_remove({MapOf(map!)}, {FindCall(map!, layout, key)})";
                // A remove whose answer is dropped — `values.remove(key);` — is a statement: a Bool slot set and
                // never read is what -Werror rejects. The Pop that follows reads nothing, so the slot is left as
                // it is: still holding the receiver, owned or lent exactly as before, for the epilogue.
                if (index + 1 < typed.EndPoint && !_labels.Contains(index + 1) &&
                    module.Instructions[index + 1].OpCode == OpCode.Pop)
                {
                    _body.Append("    (void)").Append(remove).AppendLine(";");
                    return true;
                }
                return TryStore(index, receiver, remove, BooleanType, owned: false, out reason);
            }

            case ("clear", 0):
            {
                _body.Append("    froglet_map_clear(").Append(MapOf(map!)).AppendLine(");");
                if (!TryGetPushedType(index, out IlValueType pushed, out reason))
                    return false;
                ForgetSlot(receiver);
                return TryStore(index, receiver, "froglet_null()", pushed, owned: false, out reason);
            }

            default:
                reason = UnsupportedMap($"the Map method '{name}' with {arguments} argument(s)");
                return false;
        }
    }
}
