using Froglet.Bytecode;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// One probe where a program writes three: <c>if (m.containsKey(k)) { m[k] = m[k] + 1; }</c> looks the key up
/// in <c>containsKey</c>, again in the read and again in the store. The first lookup's slot answers the other
/// two, as long as nothing in between could have moved the entries or changed which key or map is meant.
/// </summary>
/// <remarks>
/// <para>
/// A lookup is remembered by the locals the map and the key were read from — not by the C expressions,
/// which name stack slots that are reused — and only within straight-line code: a label forgets every one,
/// because another path may arrive there. A store into either local forgets the lookups that name it. Every
/// instruction that could change any map (a store, a removal, a clear, a call, iteration, which compacts) or
/// that the emitter does not know forgets all of them, so an aliasing local — two names for one map — cannot
/// see a slot that moved. A store through a remembered lookup writes the slot directly when the key was
/// found, inserts it otherwise, and is then the one lookup left.
/// </para>
/// <para>
/// Measured on the map-int kernel, the two lookups this saves were most of the gap to the hand-written hash
/// table, which probes once.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>A remembered lookup: the map's local, the key's local, and the C variable holding the slot.</summary>
    private readonly record struct MapLookup(int MapLocal, int KeyLocal, string Slot);

    private readonly List<MapLookup> _mapLookups = [];

    /// <summary>For each stack depth, the local whose value it holds, as LoadLocal pushed it.</summary>
    private readonly Dictionary<int, int> _slotOrigins = [];

    private int _lastTracked = -1;

    /// <summary>
    /// Brings the origins and the lookups up to the instruction at <paramref name="index"/>: the effects of
    /// any instruction since the last one seen — one the emitter fused into its predecessor never comes here —
    /// then this one's own invalidations. Called before the instruction is emitted.
    /// </summary>
    private void TrackBefore(int index)
    {
        for (int skipped = Math.Max(_lastTracked + 1, _function.EntryPoint); skipped < index; skipped++)
        {
            if (typed.States[skipped - _function.EntryPoint] is { } skippedState)
                ApplyEffect(skipped, module.Instructions[skipped], skippedState.Stack.Count);
        }
        _lastTracked = index;
        if (_labels.Contains(index))
        {
            _slotOrigins.Clear();
            _mapLookups.Clear();
            _sliceViewLocals.Clear();
            _sliceViewSlots.Clear();
        }
    }

    /// <summary>Records what the instruction at <paramref name="index"/> does to the origins and lookups.</summary>
    private void TrackAfter(int index, Instruction instruction, FlowState state)
    {
        ApplyEffect(index, instruction, state.Stack.Count);
        ForgetConsumedStaticStrings(index, instruction, state.Stack.Count);
    }

    /// <summary>
    /// The sum-types emitter's C literals (<c>_staticStrings</c>) describe stack slots, and it clears them only
    /// at labels and above the stack top, because it used to consume every one itself. An instruction that
    /// reaches the general emitter — a String member, a concatenation — consumes such a slot and writes its
    /// result there, so the literal it leaves behind would describe a value the slot no longer holds. The
    /// entries for every depth the instruction consumed or rewrote are dropped; a duplicate keeps its copy's.
    /// </summary>
    private void ForgetConsumedStaticStrings(int index, Instruction instruction, int depth)
    {
        if (instruction.OpCode == OpCode.Duplicate || _staticStrings.Count == 0)
            return;
        int after = StateAt(index + 1)?.Stack.Count ?? 0;
        int from = PopCount(instruction) is { } pops ? depth - pops : Math.Max(0, after - 1);
        foreach (int slot in _staticStrings.Keys.Where(slot => slot >= from).ToList())
        {
            _staticStrings.Remove(slot);
            _backedText.Remove(slot);
        }
    }

    private void ApplyEffect(int index, Instruction instruction, int depth)
    {
        if (!KeepsMapLookups(instruction, depth))
            _mapLookups.Clear();
        if (instruction.OpCode == OpCode.StoreLocal)
        {
            _mapLookups.RemoveAll(lookup => lookup.MapLocal == instruction.Operand || lookup.KeyLocal == instruction.Operand);
            foreach (int slot in _slotOrigins.Where(origin => origin.Value == instruction.Operand).Select(origin => origin.Key).ToList())
                _slotOrigins.Remove(slot);
        }

        if (PopCount(instruction) is not { } pops)
        {
            _slotOrigins.Clear();
            return;
        }
        int? duplicated = instruction.OpCode == OpCode.Duplicate && _slotOrigins.TryGetValue(depth - 1, out int source)
            ? source
            : null;
        foreach (int slot in _slotOrigins.Keys.Where(slot => slot >= depth - pops).ToList())
            _slotOrigins.Remove(slot);
        if (instruction.OpCode == OpCode.LoadLocal)
            _slotOrigins[depth] = instruction.Operand;
        else if (duplicated is { } origin)
            _slotOrigins[depth] = origin;
        _ = index;
    }

    /// <summary>How many operands an instruction consumes, for the ones whose effect on the stack is known.</summary>
    private static int? PopCount(Instruction instruction) => instruction.OpCode switch
    {
        OpCode.LoadLocal or OpCode.LoadConstant or OpCode.Duplicate => 0,
        OpCode.CreateMap => instruction.Operand * 2,
        OpCode.Pop or OpCode.StoreLocal or OpCode.JumpIfFalse or OpCode.Negate or OpCode.Not or OpCode.CheckType or
            OpCode.CastType or OpCode.CopyValue or OpCode.GetNativeProperty or OpCode.ToBoolean or OpCode.LoadReference or
            OpCode.GetIterationVersion => 1,
        OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder or OpCode.Equal or
            OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or
            OpCode.GetIndex or OpCode.CreateIndexReference or OpCode.StoreReference or OpCode.StoreReferenceDiscard or
            OpCode.GetIterationCount or OpCode.AppendChildren => 2,
        OpCode.SetIndex or OpCode.GetIterationItem or OpCode.GetIterationValue => 3,
        OpCode.CallNativeMethod => instruction.Operand2 + 1,
        OpCode.CallNative => instruction.Operand2,
        OpCode.CreateList => instruction.Operand,
        _ => null
    };

    /// <summary>
    /// Whether an instruction leaves every map's entries where they are. A map store is not on the list: the
    /// emitter forgets the lookups itself and remembers the one it stored through.
    /// </summary>
    private bool KeepsMapLookups(Instruction instruction, int depth) => instruction.OpCode switch
    {
        OpCode.LoadLocal or OpCode.LoadConstant or OpCode.Duplicate or OpCode.Pop or OpCode.CopyValue or
            OpCode.CheckType or OpCode.CastType or OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or
            OpCode.Remainder or OpCode.Negate or OpCode.Not or OpCode.Less or
            OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or OpCode.JumpIfFalse or
            OpCode.ToBoolean or OpCode.GetNativeProperty or OpCode.GetIndex or OpCode.CreateIndexReference or
            OpCode.LoadReference or OpCode.CreateList or OpCode.CreateMap or OpCode.StoreLocal or
            OpCode.SetIndex or OpCode.StoreReference or OpCode.StoreReferenceDiscard or OpCode.AppendChildren => true,
        // An equality can run `equals` hooks, and an impure one can change a map (CFunctionEmitter.MapHooks.cs).
        OpCode.Equal or OpCode.NotEqual => EqualityKeepsMapLookups,
        // A display can run `toString` hooks, which can change a map.
        OpCode.CallNative => nativeFunctionName?.Invoke(instruction.Operand) is "std.str" or "std.print" &&
            !DisplayCanRunHooks(instruction, depth),
        // A list's search runs `equals` hooks too.
        OpCode.CallNativeMethod => EqualityKeepsMapLookups && (MemberName(instruction) is "containsKey" or "get" or
            "length" or "contains" or "indexOf" or "startsWith" or "endsWith" or "substring" or "replace" or
            "trim" or "toUpper" or "toLower" or "isEmpty" or "add" or "set" ||
            !IsMapReceiver(depth - instruction.Operand2 - 1, instruction)),
        _ => false
    };

    private bool IsMapReceiver(int receiver, Instruction instruction)
    {
        _ = instruction;
        return _currentState is { } state && receiver >= 0 && receiver < state.Stack.Count &&
            CValueModel.TryGetMapLayout(module, Effective(state, receiver).DynamicTypeName) is not null;
    }

    private FlowState? _currentState;

    /// <summary>The remembered lookup for the map and key at these depths, when both came from locals.</summary>
    private string? RememberedLookupAt(int mapDepth, int keyDepth) =>
        RememberedLookup(OriginOf(mapDepth), OriginOf(keyDepth));

    private string? RememberedLookup(int? mapLocal, int? keyLocal)
    {
        if (mapLocal is not { } map || keyLocal is not { } key)
            return null;
        foreach (MapLookup lookup in _mapLookups)
        {
            if (lookup.MapLocal == map && lookup.KeyLocal == key)
                return lookup.Slot;
        }
        return null;
    }

    /// <summary>Remembers a lookup's slot, when the map and the key at these depths came from locals.</summary>
    private void RememberLookupAt(int mapDepth, int keyDepth, string slot) =>
        RememberLookup(OriginOf(mapDepth), OriginOf(keyDepth), slot);

    private void RememberLookup(int? mapLocal, int? keyLocal, string slot)
    {
        if (mapLocal is not { } map || keyLocal is not { } key)
            return;
        _mapLookups.RemoveAll(lookup => lookup.MapLocal == map && lookup.KeyLocal == key);
        _mapLookups.Add(new MapLookup(map, key, slot));
    }

    private int? OriginOf(int depth) => _slotOrigins.TryGetValue(depth, out int local) ? local : null;
}
