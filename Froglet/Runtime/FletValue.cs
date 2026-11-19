using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Froglet.Bytecode;
using Froglet.Hosting;

namespace Froglet.Runtime;

public readonly struct FletValue : IEquatable<FletValue>
{
    private readonly long _integer;
    private readonly double _float;
    private readonly string? _string;
    private readonly FletObject? _object;
    private readonly object? _collection;
    private readonly NativeMemberDescriptor? _referenceMember;
    private readonly FletReferenceKind _referenceKind;
    private readonly Length _length;

    private FletValue(
        FletValueKind kind,
        long integer = 0,
        double floatValue = 0,
        string? stringValue = null,
        FletObject? objectValue = null,
        object? collectionValue = null,
        NativeMemberDescriptor? referenceMember = null,
        FletReferenceKind referenceKind = default,
        Length lengthValue = default)
    {
        Kind = kind;
        _integer = integer;
        _float = floatValue;
        _string = stringValue;
        _object = objectValue;
        _collection = collectionValue;
        _referenceMember = referenceMember;
        _referenceKind = referenceKind;
        _length = lengthValue;
    }

    public static FletValue Null { get; } = new(FletValueKind.Null);

    public static FletValue True { get; } = new(FletValueKind.Bool, integer: 1);

    public static FletValue False { get; } = new(FletValueKind.Bool);

    public FletValueKind Kind { get; }

    public static FletValue FromInteger(long value) => new(FletValueKind.Integer, integer: value);

    public static FletValue FromBoolean(bool value) => value ? True : False;

    public static FletValue FromFloat(double value) => new(FletValueKind.Float, floatValue: value);

    /// <summary>Creates a context-preserving Froglet Length value.</summary>
    public static FletValue FromLength(Length value)
    {
        if (!double.IsFinite(value.Value))
            throw new ArgumentOutOfRangeException(nameof(value), "A Length value must be finite.");
        if (!Enum.IsDefined(value.Unit))
            throw new ArgumentOutOfRangeException(nameof(value), "A Length value must use a supported unit.");
        return new FletValue(FletValueKind.Length, lengthValue: value);
    }

    /// <summary>Creates a LengthUnit enum value.</summary>
    public static FletValue FromLengthUnit(LengthUnit value)
    {
        if (!Enum.IsDefined(value))
            throw new ArgumentOutOfRangeException(nameof(value));
        return new FletValue(FletValueKind.LengthUnit, integer: (long)value);
    }

    public static FletValue FromString(string value) =>
        new(FletValueKind.String, stringValue: value ?? throw new ArgumentNullException(nameof(value)));

    public static FletValue FromNativeObject(string typeName, long handle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        if (handle <= 0)
            throw new ArgumentOutOfRangeException(nameof(handle), "A native object handle must be positive.");

        return new FletValue(FletValueKind.NativeObject, integer: handle, stringValue: typeName);
    }

    internal static FletValue FromObject(FletObject value) =>
        new(FletValueKind.Object, objectValue: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromList(FletList value) =>
        new(FletValueKind.List, collectionValue: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromMap(FletMap value) =>
        new(FletValueKind.Map, collectionValue: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromError(FletRuntimeError value) =>
        new(FletValueKind.Error, collectionValue: value ?? throw new ArgumentNullException(nameof(value)));

    // Payloads and record fields are snapshotted from already-created values. Do not add a direct
    // back-reference or mutable structural child: cyclic structural roots compare by identity.
    internal static FletValue FromEnum(string enumName, string variantName, IReadOnlyList<FletValue> payload) =>
        new(FletValueKind.Enum, collectionValue: new FletEnumValue(enumName, variantName, payload.ToArray()));

    internal static FletValue FromRecord(FletRecordDefinition definition, IReadOnlyList<FletValue> fields) =>
        new(FletValueKind.Record, collectionValue: new FletRecordValue(definition, fields));

    internal FletRecordValue AsRecord() => Kind == FletValueKind.Record
        ? (FletRecordValue)_collection!
        : throw new InvalidOperationException($"Expected Record, found {Kind}.");

    internal FletEnumValue AsEnum() => Kind == FletValueKind.Enum
        ? (FletEnumValue)_collection!
        : throw new InvalidOperationException($"Expected Enum, found {Kind}.");

    internal static FletValue FromClosure(FletClosure value) =>
        new(FletValueKind.Function, collectionValue: value ?? throw new ArgumentNullException(nameof(value)));

    internal FletClosure AsClosure() => Kind == FletValueKind.Function
        ? (FletClosure)_collection!
        : throw new InvalidOperationException($"Expected Function, found {Kind}.");

    internal static FletValue FromLocalReference(int stackIndex) =>
        new(FletValueKind.Reference, integer: stackIndex, referenceKind: FletReferenceKind.Local);

    internal static FletValue FromGlobalReference(int slot) =>
        new(FletValueKind.Reference, integer: slot, referenceKind: FletReferenceKind.Global);

    internal static FletValue FromObjectFieldReference(FletObject value, int fieldSlot) =>
        new(
            FletValueKind.Reference,
            integer: fieldSlot,
            objectValue: value,
            referenceKind: FletReferenceKind.ObjectField);

    internal static FletValue FromNativePropertyReference(
        FletValue receiver,
        NativeMemberDescriptor member)
    {
        if (receiver.Kind != FletValueKind.NativeObject)
            throw new ArgumentException("A native property reference requires a native object.", nameof(receiver));
        ArgumentNullException.ThrowIfNull(member);
        return new FletValue(
            FletValueKind.Reference,
            integer: receiver._integer,
            stringValue: receiver._string,
            referenceMember: member,
            referenceKind: FletReferenceKind.NativeProperty);
    }

    /// <summary>Creates a ref value backed by a mutable C# cell.</summary>
    public static FletValue FromReferenceCell(FletReferenceCell cell) =>
        new(
            FletValueKind.Reference,
            collectionValue: cell ?? throw new ArgumentNullException(nameof(cell)),
            referenceKind: FletReferenceKind.External);

    internal static FletValue FromIndexReference(FletValue receiver, FletValue index) =>
        new(
            FletValueKind.Reference,
            collectionValue: new FletIndexReference(receiver, index),
            referenceKind: FletReferenceKind.Index);

    public long AsInteger() => Kind == FletValueKind.Integer
        ? _integer
        : throw new InvalidOperationException($"Expected Integer, found {Kind}.");

    public bool AsBoolean() => Kind == FletValueKind.Bool
        ? _integer != 0
        : throw new InvalidOperationException($"Expected Bool, found {Kind}.");

    public double AsFloat() => Kind switch
    {
        FletValueKind.Integer => _integer,
        FletValueKind.Float => _float,
        _ => throw new InvalidOperationException($"Expected a number, found {Kind}.")
    };

    public string AsString() => Kind == FletValueKind.String
        ? _string!
        : throw new InvalidOperationException($"Expected String, found {Kind}.");

    /// <summary>Gets the inline Length struct carried by this value.</summary>
    public Length AsLength() => Kind == FletValueKind.Length
        ? _length
        : throw new InvalidOperationException($"Expected Length, found {Kind}.");

    /// <summary>Gets the LengthUnit enum carried by this value.</summary>
    public LengthUnit AsLengthUnit() => Kind == FletValueKind.LengthUnit
        ? (LengthUnit)_integer
        : throw new InvalidOperationException($"Expected LengthUnit, found {Kind}.");

    public string NativeTypeName => Kind == FletValueKind.NativeObject
        ? _string!
        : throw new InvalidOperationException($"Expected NativeObject, found {Kind}.");

    public long AsNativeHandle() => Kind == FletValueKind.NativeObject
        ? _integer
        : throw new InvalidOperationException($"Expected NativeObject, found {Kind}.");

    /// <summary>Gets the mutable cell carried by an external native ref argument.</summary>
    public FletReferenceCell AsReferenceCell() =>
        Kind == FletValueKind.Reference && _referenceKind == FletReferenceKind.External
            ? (FletReferenceCell)_collection!
            : throw new InvalidOperationException("Expected an external ref value.");

    public string ObjectTypeName => Kind == FletValueKind.Object
        ? _object!.ClassDefinition.Name
        : throw new InvalidOperationException($"Expected Object, found {Kind}.");

    internal FletObject AsObject() => Kind == FletValueKind.Object
        ? _object!
        : throw new InvalidOperationException($"Expected Object, found {Kind}.");

    internal FletList AsList() => Kind == FletValueKind.List
        ? (FletList)_collection!
        : throw new InvalidOperationException($"Expected List, found {Kind}.");

    internal FletMap AsMap() => Kind == FletValueKind.Map
        ? (FletMap)_collection!
        : throw new InvalidOperationException($"Expected Map, found {Kind}.");

    public FletRuntimeError AsError() => Kind == FletValueKind.Error
        ? (FletRuntimeError)_collection!
        : throw new InvalidOperationException($"Expected Error, found {Kind}.");

    internal FletReferenceKind ReferenceKind => Kind == FletValueKind.Reference
        ? _referenceKind
        : throw new InvalidOperationException($"Expected Reference, found {Kind}.");

    internal int ReferenceSlot => Kind == FletValueKind.Reference
        ? checked((int)_integer)
        : throw new InvalidOperationException($"Expected Reference, found {Kind}.");

    internal FletObject ReferenceObject =>
        Kind == FletValueKind.Reference && _referenceKind == FletReferenceKind.ObjectField
            ? _object!
            : throw new InvalidOperationException("Expected an object field reference.");

    internal NativeMemberDescriptor ReferenceMember =>
        Kind == FletValueKind.Reference && _referenceKind == FletReferenceKind.NativeProperty
            ? _referenceMember!
            : throw new InvalidOperationException("Expected a native property reference.");

    internal FletValue ReferenceNativeReceiver =>
        Kind == FletValueKind.Reference && _referenceKind == FletReferenceKind.NativeProperty
            ? FromNativeObject(_string!, _integer)
            : throw new InvalidOperationException("Expected a native property reference.");

    internal FletReferenceCell ReferenceCell =>
        Kind == FletValueKind.Reference && _referenceKind == FletReferenceKind.External
            ? (FletReferenceCell)_collection!
            : throw new InvalidOperationException("Expected an external reference.");

    internal FletIndexReference ReferenceIndex =>
        Kind == FletValueKind.Reference && _referenceKind == FletReferenceKind.Index
            ? (FletIndexReference)_collection!
            : throw new InvalidOperationException("Expected an index reference.");

    internal bool HasSameReferenceTarget(FletValue other)
    {
        if (Kind != FletValueKind.Reference || other.Kind != FletValueKind.Reference ||
            _referenceKind != other._referenceKind)
        {
            return false;
        }
        return _referenceKind switch
        {
            FletReferenceKind.Local or FletReferenceKind.Global => _integer == other._integer,
            FletReferenceKind.ObjectField =>
                _integer == other._integer && ReferenceEquals(_object, other._object),
            FletReferenceKind.NativeProperty =>
                _integer == other._integer &&
                string.Equals(_string, other._string, StringComparison.Ordinal) &&
                ReferenceEquals(_referenceMember, other._referenceMember),
            FletReferenceKind.Index =>
                ReferenceIndex.Receiver.Equals(other.ReferenceIndex.Receiver) &&
                ReferenceIndex.Index.Equals(other.ReferenceIndex.Index),
            FletReferenceKind.External => ReferenceEquals(_collection, other._collection),
            _ => false
        };
    }

    [ThreadStatic]
    private static FletValueDisplayContext? _activeDisplayContext;

    public string ToDisplayString()
    {
        FletValueDisplayContext? existing = _activeDisplayContext;
        if (existing is not null)
            return ToDisplayString(existing, depth: 0);

        FletValueDisplayContext context = new();
        _activeDisplayContext = context;
        try
        {
            return ToDisplayString(context, depth: 0);
        }
        finally
        {
            _activeDisplayContext = null;
        }
    }

    internal string ToDisplayString(FletValueDisplayContext context, int depth)
    {
        if (!context.TryVisit(depth))
            return context.Limit();

        return Kind switch
        {
            FletValueKind.Null => context.Append("null"),
            FletValueKind.Bool => context.Append(_integer != 0 ? "true" : "false"),
            FletValueKind.Integer => context.Append(_integer.ToString(CultureInfo.InvariantCulture)),
            FletValueKind.Float => context.Append(_float.ToString("G", CultureInfo.InvariantCulture)),
            FletValueKind.Length => context.Append(
                $"{_length.Value.ToString("G", CultureInfo.InvariantCulture)}{_length.UnitText}"),
            FletValueKind.LengthUnit => context.Append(LengthUnitText((LengthUnit)_integer)),
            FletValueKind.String => context.Append(_string!),
            FletValueKind.NativeObject => context.Append($"<{_string} #{_integer}>"),
            FletValueKind.Object => FormatObject(AsObject(), context, depth),
            FletValueKind.List => FormatList(AsList(), context, depth),
            FletValueKind.Map => FormatMap(AsMap(), context, depth),
            FletValueKind.Error => FormatError(AsError(), context),
            FletValueKind.Reference => context.Append("<ref>"),
            FletValueKind.Function => context.Append("<function>"),
            FletValueKind.Enum => FormatEnum(AsEnum(), context, depth),
            FletValueKind.Record => FormatRecord(AsRecord(), context, depth),
            _ => throw new InvalidOperationException($"Unknown Froglet value kind: {Kind}.")
        };
    }

    public bool Equals(FletValue other)
    {
        if (IsStructuralComposite(Kind) && ReferenceEquals(_collection, other._collection) && Kind == other.Kind)
            return true;
        if (!IsStructuralComposite(Kind) && !IsStructuralComposite(other.Kind))
        {
            if (Kind == other.Kind)
                return EqualsNonStructural(other);
            return IsNumber(Kind) && IsNumber(other.Kind) && AsFloat().Equals(other.AsFloat());
        }
        if (Kind != other.Kind)
            return false;
        if (HasStructuralCycle(this) || HasStructuralCycle(other))
            return false;

        Stack<(FletValue Left, FletValue Right)> pending = new();
        HashSet<(object Left, object Right)> compared = new(StructuralPairComparer.Instance);
        pending.Push((this, other));
        while (pending.TryPop(out (FletValue Left, FletValue Right) pair))
        {
            FletValue left = pair.Left;
            FletValue right = pair.Right;
            if (left.Kind != right.Kind)
            {
                if (!IsNumber(left.Kind) || !IsNumber(right.Kind) || !left.AsFloat().Equals(right.AsFloat()))
                    return false;
                continue;
            }

            if (left.Kind == FletValueKind.Record)
            {
                FletRecordValue leftRecord = left.AsRecord();
                FletRecordValue rightRecord = right.AsRecord();
                if (!ReferenceEquals(leftRecord.Definition, rightRecord.Definition) ||
                    leftRecord.Count != rightRecord.Count)
                {
                    return false;
                }
                if (!compared.Add((left._collection!, right._collection!)))
                    continue;
                for (int index = 0; index < leftRecord.Count; index++)
                    pending.Push((leftRecord.GetField(index), rightRecord.GetField(index)));
                continue;
            }

            if (left.Kind == FletValueKind.Enum)
            {
                FletEnumValue leftEnum = left.AsEnum();
                FletEnumValue rightEnum = right.AsEnum();
                if (!string.Equals(leftEnum.EnumName, rightEnum.EnumName, StringComparison.Ordinal) ||
                    !string.Equals(leftEnum.VariantName, rightEnum.VariantName, StringComparison.Ordinal) ||
                    leftEnum.Payload.Count != rightEnum.Payload.Count)
                {
                    return false;
                }
                if (!compared.Add((left._collection!, right._collection!)))
                    continue;
                for (int index = 0; index < leftEnum.Payload.Count; index++)
                    pending.Push((leftEnum.Payload[index], rightEnum.Payload[index]));
                continue;
            }

            if (!left.EqualsNonStructural(right))
                return false;
        }

        return true;
    }

    private bool EqualsNonStructural(FletValue other) => Kind switch
    {
        FletValueKind.Null => true,
        FletValueKind.Bool or FletValueKind.Integer => _integer == other._integer,
        FletValueKind.Float => _float.Equals(other._float),
        FletValueKind.Length => _length.Equals(other._length),
        FletValueKind.LengthUnit => _integer == other._integer,
        FletValueKind.String => string.Equals(_string, other._string, StringComparison.Ordinal),
        FletValueKind.NativeObject =>
            _integer == other._integer && string.Equals(_string, other._string, StringComparison.Ordinal),
        FletValueKind.Object => _object!.Owner.AreObjectsEqual(_object, other._object!),
        FletValueKind.List or FletValueKind.Map or FletValueKind.Function =>
            ReferenceEquals(_collection, other._collection),
        FletValueKind.Error => Equals(_collection, other._collection),
        FletValueKind.Reference => ReferenceEquals(_object, other._object) &&
            ReferenceEquals(_collection, other._collection) &&
            ReferenceEquals(_referenceMember, other._referenceMember) &&
            _referenceKind == other._referenceKind &&
            _integer == other._integer &&
            string.Equals(_string, other._string, StringComparison.Ordinal),
        _ => false
    };

    public override bool Equals(object? obj) => obj is FletValue other && Equals(other);

    public override int GetHashCode()
    {
        if (!IsStructuralComposite(Kind))
            return GetNonStructuralHashCode();

        Stack<(FletValue Value, bool Expanded)> pending = new();
        Dictionary<object, int> hashes = new(ReferenceEqualityComparer.Instance);
        HashSet<object> visiting = new(ReferenceEqualityComparer.Instance);
        pending.Push((this, false));
        while (pending.TryPop(out (FletValue Value, bool Expanded) item))
        {
            FletValue value = item.Value;
            if (!IsStructuralComposite(value.Kind))
                continue;

            object identity = value._collection!;
            if (hashes.ContainsKey(identity))
                continue;
            if (!item.Expanded)
            {
                if (!visiting.Add(identity))
                    return StructuralCycleHash;
                pending.Push((value, true));
                IReadOnlyList<FletValue> children = GetStructuralChildren(value);
                for (int index = children.Count - 1; index >= 0; index--)
                {
                    FletValue child = children[index];
                    if (IsStructuralComposite(child.Kind) && !hashes.ContainsKey(child._collection!))
                        pending.Push((child, false));
                }
                continue;
            }

            HashCode hash = new();
            hash.Add(value.Kind);
            if (value.Kind == FletValueKind.Record)
                hash.Add(RuntimeHelpers.GetHashCode(value.AsRecord().Definition));
            else
            {
                hash.Add(value.AsEnum().EnumName, StringComparer.Ordinal);
                hash.Add(value.AsEnum().VariantName, StringComparer.Ordinal);
            }
            foreach (FletValue child in GetStructuralChildren(value))
            {
                int childHash = IsStructuralComposite(child.Kind)
                    ? hashes[child._collection!]
                    : child.GetNonStructuralHashCode();
                hash.Add(childHash);
            }
            hashes[identity] = hash.ToHashCode();
            visiting.Remove(identity);
        }

        return hashes[_collection!];
    }

    private int GetNonStructuralHashCode()
    {
        if (IsNumber(Kind))
            return AsFloat().GetHashCode();

        return Kind switch
        {
            FletValueKind.Null => 0,
            FletValueKind.Bool => HashCode.Combine(Kind, _integer),
            FletValueKind.Integer => AsFloat().GetHashCode(),
            FletValueKind.String => StringComparer.Ordinal.GetHashCode(_string!),
            FletValueKind.Length => _length.GetHashCode(),
            FletValueKind.LengthUnit => HashCode.Combine(Kind, _integer),
            FletValueKind.NativeObject => HashCode.Combine(Kind, _integer, _string),
            FletValueKind.Object => _object!.Owner.GetObjectHashCode(_object),
            FletValueKind.List => StableIdentityHash(AsList().Identity),
            FletValueKind.Map => StableIdentityHash(AsMap().Identity),
            FletValueKind.Error or FletValueKind.Function => _collection!.GetHashCode(),
            FletValueKind.Reference => HashCode.Combine(
                Kind,
                _referenceKind,
                _integer,
                _string,
                _object,
                HashCode.Combine(_collection, _referenceMember)),
            _ => 0
        };
    }

    private static bool IsStructuralComposite(FletValueKind kind) =>
        kind is FletValueKind.Enum or FletValueKind.Record;

    private static IReadOnlyList<FletValue> GetStructuralChildren(FletValue value) => value.Kind switch
    {
        FletValueKind.Enum => value.AsEnum().Payload,
        FletValueKind.Record => value.AsRecord().Fields,
        _ => []
    };

    // Structural traversal only follows record fields and enum payloads; List, Map and object children are
    // compared and hashed by identity, so it never crosses a mutable container. Together with constructors
    // that snapshot already-created values, no structural cycle is reachable today. This guard is kept for
    // a future producer that could build one: such roots then compare by identity only, because combining
    // coinductive equality with traversal-order-dependent hashes would break Equals => GetHashCode.
    // Cost: two extra traversals per structural comparison; see RecordTests for the reachability evidence.
    private static bool HasStructuralCycle(FletValue root)
    {
        Stack<(FletValue Value, bool Exit)> pending = new();
        HashSet<object> visiting = new(ReferenceEqualityComparer.Instance);
        HashSet<object> complete = new(ReferenceEqualityComparer.Instance);
        pending.Push((root, false));
        while (pending.TryPop(out (FletValue Value, bool Exit) item))
        {
            object identity = item.Value._collection!;
            if (item.Exit)
            {
                visiting.Remove(identity);
                complete.Add(identity);
                continue;
            }
            if (complete.Contains(identity))
                continue;
            if (!visiting.Add(identity))
                return true;
            pending.Push((item.Value, true));
            IReadOnlyList<FletValue> children = GetStructuralChildren(item.Value);
            for (int index = children.Count - 1; index >= 0; index--)
            {
                FletValue child = children[index];
                if (IsStructuralComposite(child.Kind))
                    pending.Push((child, false));
            }
        }
        return false;
    }

    private const int StructuralCycleHash = 0x4F1BBCDC;

    private sealed class StructuralPairComparer : IEqualityComparer<(object Left, object Right)>
    {
        public static StructuralPairComparer Instance { get; } = new();

        public bool Equals((object Left, object Right) x, (object Left, object Right) y) =>
            ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right);

        public int GetHashCode((object Left, object Right) pair) => HashCode.Combine(
            RuntimeHelpers.GetHashCode(pair.Left), RuntimeHelpers.GetHashCode(pair.Right));
    }

    public override string ToString() => ToDisplayString();

    public static bool operator ==(FletValue left, FletValue right) => left.Equals(right);

    public static bool operator !=(FletValue left, FletValue right) => !left.Equals(right);

    public bool IsTruthy() => Kind switch
    {
        FletValueKind.Null => false,
        FletValueKind.Bool => AsBoolean(),
        FletValueKind.Integer => _integer != 0,
        FletValueKind.Float => _float != 0,
        FletValueKind.String => _string!.Length != 0,
        FletValueKind.List => AsList().Count != 0,
        FletValueKind.Map => AsMap().Count != 0,
        _ => true
    };

    private static int StableIdentityHash(long identity) => unchecked((int)(identity ^ (identity >> 32)));

    private static string LengthUnitText(LengthUnit unit) => unit switch
    {
        LengthUnit.Px => "px",
        LengthUnit.Em => "em",
        LengthUnit.Rem => "rem",
        LengthUnit.Vw => "vw",
        LengthUnit.Vh => "vh",
        LengthUnit.Percent => "%",
        LengthUnit.Fr => "fr",
        _ => throw new InvalidOperationException($"Unknown LengthUnit value '{unit}'.")
    };

    private static string FormatError(FletRuntimeError error, FletValueDisplayContext context)
    {
        StringBuilder result = new();
        result.Append(context.Append("Error("));
        result.Append(context.Append(error.Code));
        result.Append(context.Append("): "));
        result.Append(context.Append(error.Message));
        return result.ToString();
    }

    private static string FormatRecord(FletRecordValue value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Cycle();
        try
        {
            return FormatNamedValues(value.RecordName, value.Fields, context, depth);
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static string FormatEnum(FletEnumValue value, FletValueDisplayContext context, int depth)
    {
        if (value.Payload.Count == 0)
            return context.Append(value.VariantName);
        if (!context.EnterComposite(value))
            return context.Cycle();
        try
        {
            return FormatNamedValues(value.VariantName, value.Payload, context, depth);
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static string FormatObject(FletObject value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Cycle();
        try
        {
            return value.Owner.GetObjectDisplayString(value, context, depth + 1);
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    internal static string FormatObjectFields(
        string name, IEnumerable<FletValue> fields, FletValueDisplayContext context, int depth) =>
        FormatNamedValues(name, fields, context, depth);

    private static string FormatNamedValues(
        string name, IEnumerable<FletValue> fields, FletValueDisplayContext context, int depth)
    {
        StringBuilder result = new();
        result.Append(context.Append(name));
        result.Append(context.Append("("));
        bool first = true;
        foreach (FletValue field in fields)
        {
            if (context.IsLimited)
                break;
            if (!first)
                result.Append(context.Append(", "));
            first = false;
            result.Append(field.ToDisplayString(context, depth + 1));
        }
        if (!context.IsLimited)
            result.Append(context.Append(")"));
        return result.ToString();
    }

    private static string FormatList(FletList value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Append("[...]");
        try
        {
            StringBuilder result = new();
            result.Append(context.Append("["));
            for (int index = 0; index < value.Count && !context.IsLimited; index++)
            {
                if (index > 0)
                    result.Append(context.Append(", "));
                if (!context.IsLimited)
                    result.Append(value.Values[index].ToDisplayString(context, depth + 1));
            }
            if (!context.IsLimited)
                result.Append(context.Append("]"));
            return result.ToString();
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static string FormatMap(FletMap value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Append("{...}");
        try
        {
            StringBuilder result = new();
            result.Append(context.Append("{"));
            bool first = true;
            foreach (KeyValuePair<FletValue, FletValue> entry in value.Entries)
            {
                if (context.IsLimited)
                    break;
                if (!first)
                    result.Append(context.Append(", "));
                first = false;
                if (context.IsLimited)
                    break;
                result.Append(entry.Key.ToDisplayString(context, depth + 1));
                if (context.IsLimited)
                    break;
                result.Append(context.Append(": "));
                if (!context.IsLimited)
                    result.Append(entry.Value.ToDisplayString(context, depth + 1));
            }
            if (!context.IsLimited)
                result.Append(context.Append("}"));
            return result.ToString();
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static bool IsNumber(FletValueKind kind) =>
        kind is FletValueKind.Integer or FletValueKind.Float;
}
