using System.Runtime.CompilerServices;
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
    public IReadOnlyList<string> TypeNames => Definition.TypeNames;
    public int Count => _fields.Length;
    public bool IsType(string typeName) => TypeNames.Contains(typeName, StringComparer.Ordinal);
    public FletValue GetField(int index) => _fields[index];
    public IReadOnlyList<FletValue> Fields => _fields;

    public FletRecordValue WithField(int index, FletValue value)
    {
        FletValue[] copy = (FletValue[])_fields.Clone();
        copy[index] = value;
        return new FletRecordValue(Definition, copy);
    }

    public bool Equals(FletRecordValue? other)
    {
        if (other is null || !ReferenceEquals(Definition, other.Definition) || _fields.Length != other._fields.Length)
            return false;
        for (int index = 0; index < _fields.Length; index++)
        {
            if (!_fields[index].Equals(other._fields[index]))
                return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is FletRecordValue other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(RuntimeHelpers.GetHashCode(Definition));
        foreach (FletValue field in _fields)
            hash.Add(field);
        return hash.ToHashCode();
    }

    public string ToDisplayString() =>
        $"{RecordName}(" + string.Join(", ", _fields.Select(field => field.ToDisplayString())) + ")";
}
