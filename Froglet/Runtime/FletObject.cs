using Froglet.Bytecode;

namespace Froglet.Runtime;

internal sealed class FletObject
{
    private readonly FletValue[] _fields;

    public FletObject(IFletObjectRuntime owner, FletClass classDefinition, long identity)
    {
        Owner = owner;
        ClassDefinition = classDefinition;
        Identity = identity;
        IReadOnlyList<FletField> fields = classDefinition.Fields;
        _fields = fields.Count == 0 ? [] : new FletValue[fields.Count];
        for (int index = 0; index < _fields.Length; index++)
            _fields[index] = CreateFieldDefault(fields[index]);
    }

    public FletClass ClassDefinition { get; }

    public IFletObjectRuntime Owner { get; }

    public long Identity { get; }

    private FletValue CreateFieldDefault(FletField field) => field.DefaultKind switch
    {
        FletFieldDefaultKind.EmptyList => Owner.CreateDefaultList(),
        FletFieldDefaultKind.EmptyMap => Owner.CreateDefaultMap(),
        FletFieldDefaultKind.EmptySet => Owner.CreateEmptyCollection(FletValueKind.Set),
        FletFieldDefaultKind.EmptyDeque => Owner.CreateEmptyCollection(FletValueKind.Deque),
        FletFieldDefaultKind.EmptyPriorityQueue => Owner.CreateEmptyCollection(FletValueKind.PriorityQueue),
        FletFieldDefaultKind.EmptySortedSet => Owner.CreateEmptyCollection(FletValueKind.SortedSet),
        FletFieldDefaultKind.EmptySortedMap => Owner.CreateEmptyCollection(FletValueKind.SortedMap),
        FletFieldDefaultKind.EmptySlotMap => Owner.CreateEmptyCollection(FletValueKind.SlotMap),
        _ => field.DefaultValue
    };

    public FletValue GetField(int slot) => _fields[slot];

    public bool TryGetField(string name, out FletValue value)
    {
        for (int index = 0; index < ClassDefinition.Fields.Count; index++)
        {
            if (!string.Equals(ClassDefinition.Fields[index].Name, name, StringComparison.Ordinal))
                continue;
            value = _fields[index];
            return true;
        }

        value = FletValue.Null;
        return false;
    }

    public void SetField(int slot, FletValue value)
    {
        _fields[slot] = value;
    }

    public FletObject Copy(long identity)
    {
        FletObject copy = new(Owner, ClassDefinition, identity);
        for (int index = 0; index < _fields.Length; index++)
            copy._fields[index] = Owner.CopyValue(_fields[index]);
        return copy;
    }

    public IEnumerable<FletValue> FieldValues => _fields;
}
