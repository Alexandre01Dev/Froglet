using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>Immutable, shallow value storage for a user-defined record.</summary>
/// <remarks>
/// <para>
/// This is the contract every record value satisfies, and it carries no storage of its own. The virtual machine
/// stores fields as one <see cref="FletValue"/> array (<see cref="FletArrayRecordValue"/>). The typed IL tier
/// generates one sealed subclass per record definition, holding the fields as typed .NET fields, so a record it
/// builds is already a runtime record: handing it to the host, the virtual machine or a dynamic operation wraps
/// the same object instead of copying it into an array. Having no field here is what lets such a subclass be as
/// small as the C# record it stands for.
/// </para>
/// <para>
/// The field array of the array form is never written to after construction — <see cref="WithField"/> clones
/// instead — so two record values may safely share one array. That is why ownership is part of this type's API
/// rather than a detail: <see cref="Create"/> copies, because it cannot know what a caller will still do with the
/// list it was handed, while <see cref="Adopt"/> and <see cref="Duplicate"/> take an array that is already nobody
/// else's to change.
/// </para>
/// </remarks>
internal abstract class FletRecordValue : IEquatable<FletRecordValue>
{
    /// <summary>For subclasses only: the array form here, and the typed forms the IL tier generates.</summary>
    protected FletRecordValue()
    {
    }

    /// <summary>
    /// Builds a record from fields the caller keeps. The list is copied, since an
    /// <see cref="IReadOnlyList{T}"/> says nothing about who may still write to it.
    /// </summary>
    public static FletRecordValue Create(FletRecordDefinition definition, IReadOnlyList<FletValue> fields) =>
        new FletArrayRecordValue(definition, fields.ToArray());

    /// <summary>
    /// Builds a record over an array the caller gives up: freshly allocated, or already owned by a record
    /// value and therefore immutable. Writing to it afterwards would change a record that is already built,
    /// which is why the callers are the two backends' record handlers and nothing else.
    /// </summary>
    internal static FletRecordValue Adopt(FletRecordDefinition definition, FletValue[] ownedFields) =>
        new FletArrayRecordValue(definition, ownedFields);

    /// <summary>
    /// A second record value over the same fields. A record copy observes no difference from a deep copy,
    /// because nothing can write through either one.
    /// </summary>
    internal abstract FletRecordValue Duplicate();

    public abstract FletRecordDefinition Definition { get; }

    public string RecordName => Definition.Name;

    public abstract int Count { get; }

    public abstract FletValue GetField(int index);

    /// <summary>The fields in declaration order. The typed forms build the list on request.</summary>
    public virtual IReadOnlyList<FletValue> Fields
    {
        get
        {
            FletValue[] fields = new FletValue[Count];
            for (int index = 0; index < fields.Length; index++)
                fields[index] = GetField(index);
            return fields;
        }
    }

    /// <summary>A copy with one field replaced. The value has already met the field's contract.</summary>
    public virtual FletRecordValue WithField(int index, FletValue value)
    {
        FletValue[] copy = new FletValue[Count];
        for (int field = 0; field < copy.Length; field++)
            copy[field] = GetField(field);
        copy[index] = value;
        return Adopt(Definition, copy);
    }

    // Wrapping `this` rather than rebuilding from the fields: comparing, hashing or printing a record used to
    // construct a whole second record value, array copy included, which is a strange price for a read.
    public bool Equals(FletRecordValue? other) => other is not null &&
        FletValue.FromRecordValue(this).Equals(FletValue.FromRecordValue(other));

    public override bool Equals(object? obj) => obj is FletRecordValue other && Equals(other);

    public override int GetHashCode() => FletValue.FromRecordValue(this).GetHashCode();

    public string ToDisplayString() => FletValue.FromRecordValue(this).ToDisplayString();
}

/// <summary>A record whose fields are one <see cref="FletValue"/> array: the virtual machine's form.</summary>
internal sealed class FletArrayRecordValue : FletRecordValue
{
    private readonly FletValue[] _fields;

    internal FletArrayRecordValue(FletRecordDefinition definition, FletValue[] ownedFields)
    {
        Definition = definition;
        _fields = ownedFields;
    }

    internal override FletRecordValue Duplicate() => new FletArrayRecordValue(Definition, _fields);

    public override FletRecordDefinition Definition { get; }

    public override int Count => _fields.Length;

    public override FletValue GetField(int index) => _fields[index];

    public override IReadOnlyList<FletValue> Fields => _fields;

    public override FletRecordValue WithField(int index, FletValue value)
    {
        FletValue[] copy = (FletValue[])_fields.Clone();
        copy[index] = value;
        return new FletArrayRecordValue(Definition, copy);
    }
}

/// <summary>
/// A record of one to four fields held in the object itself, the virtual machine's form for small records: one
/// object where the array form takes two. A record of two fields is 72 bytes here and 104 as an array record.
/// </summary>
/// <remarks>
/// It is its own field list (<see cref="Fields"/> is <c>this</c>), so structural equality, hashing and display, which
/// read the fields by index, read them in place rather than from a copy.
/// </remarks>
internal abstract class FletInlineRecordValue : FletRecordValue, IReadOnlyList<FletValue>
{
    private protected FletInlineRecordValue(FletRecordDefinition definition) => Definition = definition;

    /// <summary>The largest record held inline; a larger one is an array record.</summary>
    internal const int MaximumFields = 4;

    /// <summary>A record over copies of <paramref name="fields"/>: inline up to four fields, an array record beyond.</summary>
    internal static FletRecordValue Create(FletRecordDefinition definition, ReadOnlySpan<FletValue> fields) =>
        fields.Length switch
        {
            1 => new One(definition, fields[0]),
            2 => new Two(definition, fields[0], fields[1]),
            3 => new Three(definition, fields[0], fields[1], fields[2]),
            4 => new Four(definition, fields[0], fields[1], fields[2], fields[3]),
            _ => Adopt(definition, fields.ToArray())
        };

    public sealed override FletRecordDefinition Definition { get; }

    public sealed override IReadOnlyList<FletValue> Fields => this;

    public FletValue this[int index] => GetField(index);

    public IEnumerator<FletValue> GetEnumerator()
    {
        for (int index = 0; index < Count; index++)
            yield return GetField(index);
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class One(FletRecordDefinition definition, FletValue first) : FletInlineRecordValue(definition)
    {
        public override int Count => 1;

        public override FletValue GetField(int index) => index == 0 ? first : throw new IndexOutOfRangeException();

        internal override FletRecordValue Duplicate() => new One(Definition, first);

        public override FletRecordValue WithField(int index, FletValue value) =>
            index == 0 ? new One(Definition, value) : throw new IndexOutOfRangeException();
    }

    private sealed class Two(FletRecordDefinition definition, FletValue first, FletValue second)
        : FletInlineRecordValue(definition)
    {
        public override int Count => 2;

        public override FletValue GetField(int index) => index switch
        {
            0 => first,
            1 => second,
            _ => throw new IndexOutOfRangeException()
        };

        internal override FletRecordValue Duplicate() => new Two(Definition, first, second);

        public override FletRecordValue WithField(int index, FletValue value) => index switch
        {
            0 => new Two(Definition, value, second),
            1 => new Two(Definition, first, value),
            _ => throw new IndexOutOfRangeException()
        };
    }

    private sealed class Three(FletRecordDefinition definition, FletValue first, FletValue second, FletValue third)
        : FletInlineRecordValue(definition)
    {
        public override int Count => 3;

        public override FletValue GetField(int index) => index switch
        {
            0 => first,
            1 => second,
            2 => third,
            _ => throw new IndexOutOfRangeException()
        };

        internal override FletRecordValue Duplicate() => new Three(Definition, first, second, third);

        public override FletRecordValue WithField(int index, FletValue value) => index switch
        {
            0 => new Three(Definition, value, second, third),
            1 => new Three(Definition, first, value, third),
            2 => new Three(Definition, first, second, value),
            _ => throw new IndexOutOfRangeException()
        };
    }

    private sealed class Four(
        FletRecordDefinition definition, FletValue first, FletValue second, FletValue third, FletValue fourth)
        : FletInlineRecordValue(definition)
    {
        public override int Count => 4;

        public override FletValue GetField(int index) => index switch
        {
            0 => first,
            1 => second,
            2 => third,
            3 => fourth,
            _ => throw new IndexOutOfRangeException()
        };

        internal override FletRecordValue Duplicate() => new Four(Definition, first, second, third, fourth);

        public override FletRecordValue WithField(int index, FletValue value) => index switch
        {
            0 => new Four(Definition, value, second, third, fourth),
            1 => new Four(Definition, first, value, third, fourth),
            2 => new Four(Definition, first, second, value, fourth),
            3 => new Four(Definition, first, second, third, value),
            _ => throw new IndexOutOfRangeException()
        };
    }
}
