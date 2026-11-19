using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>Immutable, shallow value storage for a user-defined record.</summary>
internal sealed class FletRecordValue(
    FletRecordDefinition definition, IReadOnlyList<FletValue> fields) : IEquatable<FletRecordValue>
{
    private readonly FletValue[] _fields = fields.ToArray();

    public FletRecordDefinition Definition { get; } = definition;
    public int RecordId => Definition.Id;
    public string RecordName => Definition.Name;
    public int Count => _fields.Length;
    public bool IsType(string typeName) =>
        string.Equals(Definition.RuntimeTypeName, typeName, StringComparison.Ordinal);
    public FletValue GetField(int index) => _fields[index];
    public IReadOnlyList<FletValue> Fields => _fields;

    public FletRecordValue WithField(int index, FletValue value)
    {
        FletValue[] copy = (FletValue[])_fields.Clone();
        copy[index] = value;
        return new FletRecordValue(Definition, copy);
    }

    public bool Equals(FletRecordValue? other) => other is not null &&
        FletValue.FromRecord(Definition, _fields).Equals(FletValue.FromRecord(other.Definition, other._fields));

    public override bool Equals(object? obj) => obj is FletRecordValue other && Equals(other);

    public override int GetHashCode() => FletValue.FromRecord(Definition, _fields).GetHashCode();

    public string ToDisplayString() => FletValue.FromRecord(Definition, _fields).ToDisplayString();
}
