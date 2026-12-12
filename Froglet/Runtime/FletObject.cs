using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>An instance of a Froglet class: its identity, its class and its fields.</summary>
/// <remarks>
/// This is the contract every object satisfies, and the only state it carries is the identity, which every
/// object has. The virtual machine stores fields as one <see cref="FletValue"/> array
/// (<see cref="FletArrayObject"/>). The typed IL tier generates one subclass per class, holding the fields as
/// typed .NET fields and mirroring the class hierarchy, so an object it builds is already a runtime object:
/// crossing into the host or a dynamic operation wraps the same instance, and identity is kept.
/// </remarks>
internal abstract class FletObject
{
    protected FletObject(long identity)
    {
        Identity = identity;
    }

    /// <summary>An object whose fields are one array, the virtual machine's form, with every field defaulted.</summary>
    public static FletObject Create(IFletObjectRuntime owner, FletClass classDefinition, long identity) =>
        new FletArrayObject(owner, classDefinition, identity);

    public abstract FletClass ClassDefinition { get; }

    public abstract IFletObjectRuntime Owner { get; }

    public long Identity { get; protected set; }

    public abstract FletValue GetField(int slot);

    public bool TryGetField(string name, out FletValue value)
    {
        for (int index = 0; index < ClassDefinition.Fields.Count; index++)
        {
            if (!string.Equals(ClassDefinition.Fields[index].Name, name, StringComparison.Ordinal))
                continue;
            value = GetField(index);
            return true;
        }

        value = FletValue.Null;
        return false;
    }

    /// <summary>Stores a field. The value has already met the field's contract.</summary>
    public abstract void SetField(int slot, FletValue value);

    /// <summary>A new object of the same class whose fields are copies of these, as a struct is copied.</summary>
    public abstract FletObject Copy(long identity);

    public virtual IEnumerable<FletValue> FieldValues
    {
        get
        {
            for (int index = 0; index < ClassDefinition.Fields.Count; index++)
                yield return GetField(index);
        }
    }

    /// <summary>The value a field starts with, as both backends create it.</summary>
    internal static FletValue CreateFieldDefault(IFletObjectRuntime owner, FletField field) => field.DefaultKind switch
    {
        FletFieldDefaultKind.EmptyList => owner.CreateDefaultList(field.ListForm),
        FletFieldDefaultKind.EmptyMap => owner.CreateDefaultMap(),
        FletFieldDefaultKind.EmptySet => owner.CreateEmptyCollection(FletValueKind.Set),
        FletFieldDefaultKind.EmptyDeque => owner.CreateEmptyCollection(FletValueKind.Deque),
        FletFieldDefaultKind.EmptyPriorityQueue => owner.CreateEmptyCollection(FletValueKind.PriorityQueue),
        FletFieldDefaultKind.EmptySortedSet => owner.CreateEmptyCollection(FletValueKind.SortedSet),
        FletFieldDefaultKind.EmptySortedMap => owner.CreateEmptyCollection(FletValueKind.SortedMap),
        FletFieldDefaultKind.EmptySlotMap => owner.CreateEmptyCollection(FletValueKind.SlotMap),
        _ => field.StoredDefaultValue
    };
}

/// <summary>An object whose fields are one <see cref="FletValue"/> array: the virtual machine's form.</summary>
internal sealed class FletArrayObject : FletObject
{
    private readonly FletValue[] _fields;

    private IFletObjectRuntime _owner;

    public FletArrayObject(IFletObjectRuntime owner, FletClass classDefinition, long identity)
        : base(identity)
    {
        _owner = owner;
        ClassDefinition = classDefinition;
        IReadOnlyList<FletField> fields = classDefinition.Fields;
        _fields = fields.Count == 0 ? [] : new FletValue[fields.Count];
        for (int index = 0; index < _fields.Length; index++)
            _fields[index] = CreateFieldDefault(owner, fields[index]);
    }

    public override FletClass ClassDefinition { get; }

    public override IFletObjectRuntime Owner => _owner;

    /// <summary>
    /// Makes this object belong to another runtime: one it moved to with <c>move</c>, or the one that joined the
    /// worker that built it (FROGLET_SPEC.md §10.6). Only a runtime that holds the only reference may call it.
    /// </summary>
    internal void Rehome(IFletObjectRuntime owner, long identity)
    {
        _owner = owner;
        Identity = identity;
    }

    public override FletValue GetField(int slot) => _fields[slot];

    public override void SetField(int slot, FletValue value)
    {
        _fields[slot] = value;
    }

    public override FletObject Copy(long identity)
    {
        FletArrayObject copy = new(Owner, ClassDefinition, identity);
        for (int index = 0; index < _fields.Length; index++)
            copy._fields[index] = Owner.CopyValue(_fields[index]);
        return copy;
    }

    public override IEnumerable<FletValue> FieldValues => _fields;
}
