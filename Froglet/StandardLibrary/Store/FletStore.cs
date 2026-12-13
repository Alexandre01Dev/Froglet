using Froglet.Bytecode;
using Froglet.Parsing;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Store;

/// <summary>
/// What a reload does with a store field the new code no longer declares, or declares with another type
/// (Docs/froglet/store.md). The default lets both through: a removed field is dropped, a retyped one starts from its
/// new initialiser. A host that would rather keep the old version running refuses either.
/// </summary>
internal sealed record FletStorePolicy(bool RefuseRemovals, bool RefuseTypeChanges)
{
    public static FletStorePolicy Default { get; } = new(false, false);
}

/// <summary>A store field of a module: its name, its declared type as written, and the global slot holding it.</summary>
internal readonly record struct FletStoreField(string Name, string Type, int Slot);

/// <summary>A refusal of a reload by its store policy, or a value a migration hook cannot write.</summary>
internal sealed class FletStoreException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// std.store's reload, for any runner that swaps a module's code while it runs (std.plugins today): it reads the store
/// fields of both versions, carries what it can, lets a migration hook see the old values and write new ones, holds the
/// rest against the policy, and says what it did.
/// </summary>
/// <remarks>
/// <para>
/// A store field is a top-level <c>store var name: Type = value</c>. The parser follows it with the global
/// <c>__store__name</c> holding the type as written, so the bytecode carries the schema whatever backend or strip option
/// built it.
/// </para>
/// <para>
/// The rules, applied to each field of the new code: a field the hook set takes the hook's value; a field of the same
/// name and type keeps its old value; a field whose type only widened (<c>Int</c> to <c>Float</c>, <c>T</c> to
/// <c>T?</c>) keeps its value, converted; a field new to this version starts from its initialiser. A field of the old
/// code the new code dropped, and a field whose type changed otherwise (or whose value cannot be carried, an object of a
/// class), is a conflict: the policy drops or resets it, or refuses the reload. A hook can accept a conflict, which then
/// goes through whatever the policy says.
/// </para>
/// </remarks>
internal sealed class FletStoreReload
{
    /// <summary>The reload was refused by the store policy: the old version keeps running.</summary>
    public const string RefusedCode = "FLET3116";

    private readonly Dictionary<string, FletValue> _set = new(StringComparer.Ordinal);
    private readonly HashSet<string> _accepted = new(StringComparer.Ordinal);

    public FletStoreReload(
        IReadOnlyList<(FletStoreField Field, FletValue Value)> old,
        IReadOnlyList<FletStoreField> incoming,
        FletStorePolicy policy)
    {
        Old = old;
        Incoming = incoming;
        Policy = policy;
    }

    /// <summary>The old version's fields and the values they hold.</summary>
    public IReadOnlyList<(FletStoreField Field, FletValue Value)> Old { get; }

    /// <summary>The new version's fields, holding their initial values.</summary>
    public IReadOnlyList<FletStoreField> Incoming { get; }

    public FletStorePolicy Policy { get; }

    /// <summary>Whether either version declares store fields: if neither does, the runner keeps its older rule.</summary>
    public bool UsesStore => Old.Count > 0 || Incoming.Count > 0;

    /// <summary>What the reload did, one line a field: <c>kept score</c>, <c>dropped bonus (Int)</c>, …</summary>
    public List<string> Report { get; } = [];

    /// <summary>The store fields of <paramref name="module"/>, their declared types read from its markers.</summary>
    public static IReadOnlyList<FletStoreField> FieldsOf(BytecodeModule module, Func<int, FletValue> readGlobal)
    {
        Dictionary<string, int> slots = new(StringComparer.Ordinal);
        for (int slot = 0; slot < module.GlobalNames.Count; slot++)
            slots.TryAdd(module.GlobalNames[slot], slot);
        List<FletStoreField> fields = [];
        for (int slot = 0; slot < module.GlobalNames.Count; slot++)
        {
            string name = module.GlobalNames[slot];
            if (!name.StartsWith(Parser.StoreMarkerPrefix, StringComparison.Ordinal))
                continue;
            string field = name[Parser.StoreMarkerPrefix.Length..];
            FletValue type = readGlobal(slot);
            if (field.Length > 0 && slots.TryGetValue(field, out int fieldSlot) && type.Kind == FletValueKind.String)
                fields.Add(new FletStoreField(field, type.AsString(), fieldSlot));
        }
        return fields;
    }

    /// <summary>The conflicts the policy decides, before the hook accepted any: <c>removed bonus (Int)</c>, …</summary>
    public IReadOnlyList<string> Conflicts(Func<FletValue, string, string, FletValue?> carry)
    {
        List<string> conflicts = [];
        foreach ((FletStoreField field, string? type) in Removed())
            conflicts.Add($"removed {field.Name} ({type})");
        foreach (FletStoreField field in Incoming)
        {
            if (_set.ContainsKey(field.Name) || FindOld(field.Name) is not { } old)
                continue;
            if (carry(old.Value, old.Field.Type, field.Type) is null)
                conflicts.Add($"retyped {field.Name} ({old.Field.Type} -> {field.Type})");
        }
        return conflicts;
    }

    /// <summary>The hook's value for the new version's field <paramref name="name"/>, already carried to it.</summary>
    public void Set(string name, FletValue value)
    {
        if (!Incoming.Any(field => field.Name == name))
        {
            throw new FletStoreException(RefusedCode,
                $"the new version has no store field '{name}' (its fields: {string.Join(", ", Incoming.Select(field => field.Name))}).");
        }
        _set[name] = value;
    }

    /// <summary>The hook saw the conflict on <paramref name="name"/> and lets the policy's default go through.</summary>
    public void Accept(string name) => _accepted.Add(name);

    /// <summary>
    /// Applies the reload to the new version: <paramref name="carry"/> turns an old value into one of the new version's
    /// declared type (null when it cannot), <paramref name="write"/> stores a value in a global of the new version.
    /// Throws a refusal, and writes nothing, if a conflict nobody accepted breaks the policy.
    /// </summary>
    public void Apply(Func<FletValue, string, string, FletValue?> carry, Action<int, FletValue> write)
    {
        List<string> refused = [];
        List<(int Slot, FletValue Value)> writes = [];
        foreach (FletStoreField field in Incoming)
        {
            if (_set.TryGetValue(field.Name, out FletValue migrated))
            {
                writes.Add((field.Slot, migrated));
                Report.Add($"migrated {field.Name}");
                continue;
            }
            if (FindOld(field.Name) is not { } old)
            {
                Report.Add($"added {field.Name}");
                continue;
            }
            if (carry(old.Value, old.Field.Type, field.Type) is { } carried)
            {
                writes.Add((field.Slot, carried));
                Report.Add(SameType(old.Field.Type, field.Type)
                    ? $"kept {field.Name}"
                    : $"converted {field.Name} ({old.Field.Type} -> {field.Type})");
                continue;
            }
            string what = SameType(old.Field.Type, field.Type)
                ? $"{field.Name} ({field.Type}: its value cannot be carried, an object of a class starts over)"
                : $"{field.Name} ({old.Field.Type} -> {field.Type})";
            if (Policy.RefuseTypeChanges && !_accepted.Contains(field.Name))
                refused.Add("its type changed: " + what);
            else
                Report.Add("reset " + what);
        }
        foreach ((FletStoreField field, string type) in Removed())
        {
            if (Policy.RefuseRemovals && !_accepted.Contains(field.Name))
                refused.Add($"it was removed: {field.Name} ({type})");
            else
                Report.Add($"dropped {field.Name} ({type})");
        }
        if (refused.Count > 0)
        {
            Report.Clear();
            throw new FletStoreException(RefusedCode,
                "its store policy refuses the reload, the old version keeps running: " + string.Join("; ", refused) +
                ". A migration hook can set the new fields or accept a change (Docs/froglet/store.md).");
        }
        foreach ((int slot, FletValue value) in writes)
            write(slot, value);
    }

    private IEnumerable<(FletStoreField Field, string Type)> Removed() =>
        Old.Where(old => !Incoming.Any(field => field.Name == old.Field.Name)).Select(old => (old.Field, old.Field.Type));

    private (FletStoreField Field, FletValue Value)? FindOld(string name)
    {
        foreach ((FletStoreField Field, FletValue Value) old in Old)
        {
            if (old.Field.Name == name)
                return old;
        }
        return null;
    }

    private static bool SameType(string from, string to) => string.Equals(from, to, StringComparison.Ordinal);

    // ── Carrying values ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="value"/>, declared <paramref name="from"/>, as a value of the type <paramref name="to"/> on
    /// <paramref name="target"/>: the same value for the same type or a nullable one, an Int made a Float, a deep copy of
    /// a list, a map or a record (rebuilt with the new code's record of that name), an enum by its variant's name.
    /// Null when the types differ otherwise, or the value holds an object of a class, a function or a native.
    /// </summary>
    public static FletValue? CarryData(FletValue value, string from, string to, FletVirtualMachine target)
    {
        bool fromNullable = from.EndsWith('?');
        bool toNullable = to.EndsWith('?');
        string fromBase = fromNullable ? from[..^1] : from;
        string toBase = toNullable ? to[..^1] : to;
        if (fromNullable && !toNullable && value.Kind == FletValueKind.Null)
            return null;
        if (toBase is "Any")
            return Copy(value, target);
        if (string.Equals(fromBase, toBase, StringComparison.Ordinal))
            return Copy(value, target);
        if (fromBase == "Int" && toBase == "Float")
            return value.Kind == FletValueKind.Integer ? FletValue.FromFloat(value.AsInteger()) : value.Kind == FletValueKind.Null ? value : null;
        return null;
    }

    /// <summary>A deep copy of a data value for <paramref name="target"/>, or null for one that is not data.</summary>
    private static FletValue? Copy(FletValue value, FletVirtualMachine target)
    {
        IFletObjectRuntime runtime = target;
        switch (value.Kind)
        {
        case FletValueKind.Null:
        case FletValueKind.Bool:
        case FletValueKind.Integer:
        case FletValueKind.Float:
        case FletValueKind.String:
        case FletValueKind.Error:
        case FletValueKind.Length:
        case FletValueKind.LengthUnit:
            return value;
        case FletValueKind.List:
        {
            FletValue copy = runtime.CreateDefaultList(FletListForm.General);
            FletList list = copy.AsList();
            foreach (FletValue item in value.AsList())
            {
                if (Copy(item, target) is not { } carried)
                    return null;
                list.Add(carried);
            }
            return copy;
        }
        case FletValueKind.Map:
        {
            FletValue copy = runtime.CreateDefaultMap();
            FletMap map = copy.AsMap();
            foreach (KeyValuePair<FletValue, FletValue> entry in value.AsMap().Entries)
            {
                if (Copy(entry.Key, target) is not { } key || Copy(entry.Value, target) is not { } item)
                    return null;
                map.Set(key, item);
            }
            return copy;
        }
        case FletValueKind.Enum:
        {
            FletEnumValue enumeration = value.AsEnum();
            FletValue[] payload = new FletValue[enumeration.Payload.Count];
            for (int index = 0; index < payload.Length; index++)
            {
                if (Copy(enumeration.Payload[index], target) is not { } carried)
                    return null;
                payload[index] = carried;
            }
            return FletValue.FromEnumValue(new FletArrayEnumValue(enumeration.EnumName, enumeration.VariantName, payload));
        }
        case FletValueKind.Record:
        {
            FletRecordValue record = value.AsRecord();
            FletRecordDefinition? definition = target.LoadedModule.Records.FirstOrDefault(candidate =>
                candidate.Name == record.RecordName &&
                candidate.Fields.Select(field => field.Name + ":" + field.TypeName)
                    .SequenceEqual(record.Definition.Fields.Select(field => field.Name + ":" + field.TypeName)));
            if (definition is null)
                return null;
            FletValue[] fields = new FletValue[record.Count];
            for (int index = 0; index < fields.Length; index++)
            {
                if (Copy(record.GetField(index), target) is not { } carried)
                    return null;
                fields[index] = carried;
            }
            return FletValue.FromRecordValue(FletRecordValue.Adopt(definition, fields));
        }
        default:
            return null;
        }
    }
}
