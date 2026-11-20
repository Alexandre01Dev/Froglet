using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>Immutable, shallow value storage for a user-defined record.</summary>
/// <remarks>
/// <para>
/// The field array is never written to after construction — <see cref="WithField"/> clones instead — so two
/// record values may safely share one array. That is why ownership is part of this type's API rather than a
/// detail: the <see cref="IReadOnlyList{T}"/> constructor copies, because it cannot know what a caller will
/// still do with the list it was handed, while <see cref="Adopt"/> and <see cref="Duplicate"/> take an array
/// that is already nobody else's to change.
/// </para>
/// <para>
/// This matters more than it looks. Every construction used to allocate twice: once for the array the caller
/// built from the stack or from an emitted argument list, and once for the defensive copy made here. Both the
/// virtual machine and the typed-IL backend take that path, so the copy was paid on every record built by
/// either backend.
/// </para>
/// </remarks>
internal sealed class FletRecordValue : IEquatable<FletRecordValue>
{
    private readonly FletValue[] _fields;

    /// <summary>
    /// Builds a record from fields the caller keeps. The array is copied, since an
    /// <see cref="IReadOnlyList{T}"/> says nothing about who may still write to it.
    /// </summary>
    public FletRecordValue(FletRecordDefinition definition, IReadOnlyList<FletValue> fields)
        : this(definition, fields.ToArray())
    {
    }

    private FletRecordValue(FletRecordDefinition definition, FletValue[] ownedFields)
    {
        Definition = definition;
        _fields = ownedFields;
    }

    /// <summary>
    /// Builds a record over an array the caller gives up: freshly allocated, or already owned by a record
    /// value and therefore immutable. Writing to it afterwards would change a record that is already built,
    /// which is why the callers are the two backends' record handlers and nothing else.
    /// </summary>
    internal static FletRecordValue Adopt(FletRecordDefinition definition, FletValue[] ownedFields) =>
        new(definition, ownedFields);

    /// <summary>
    /// A second record value over the same fields. A record copy observes no difference from a deep copy,
    /// because nothing can write through either one.
    /// </summary>
    internal FletRecordValue Duplicate() => new(Definition, _fields);

    public FletRecordDefinition Definition { get; }
    public string RecordName => Definition.Name;
    public int Count => _fields.Length;
    public FletValue GetField(int index) => _fields[index];
    public IReadOnlyList<FletValue> Fields => _fields;

    public FletRecordValue WithField(int index, FletValue value)
    {
        FletValue[] copy = (FletValue[])_fields.Clone();
        copy[index] = value;
        return new FletRecordValue(Definition, copy);
    }

    // Wrapping `this` rather than rebuilding from the fields: comparing, hashing or printing a record used to
    // construct a whole second record value, array copy included, which is a strange price for a read.
    public bool Equals(FletRecordValue? other) => other is not null &&
        FletValue.FromRecordValue(this).Equals(FletValue.FromRecordValue(other));

    public override bool Equals(object? obj) => obj is FletRecordValue other && Equals(other);

    public override int GetHashCode() => FletValue.FromRecordValue(this).GetHashCode();

    public string ToDisplayString() => FletValue.FromRecordValue(this).ToDisplayString();
}
