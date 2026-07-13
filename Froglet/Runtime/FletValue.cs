using System.Globalization;

namespace Froglet.Runtime;

public readonly struct FletValue : IEquatable<FletValue>
{
    private readonly long _integer;
    private readonly double _float;
    private readonly string? _string;
    private readonly FletObject? _object;
    private readonly object? _collection;

    private FletValue(
        FletValueKind kind,
        long integer = 0,
        double floatValue = 0,
        string? stringValue = null,
        FletObject? objectValue = null,
        object? collectionValue = null)
    {
        Kind = kind;
        _integer = integer;
        _float = floatValue;
        _string = stringValue;
        _object = objectValue;
        _collection = collectionValue;
    }

    public static FletValue Null { get; } = new(FletValueKind.Null);

    public static FletValue True { get; } = new(FletValueKind.Bool, integer: 1);

    public static FletValue False { get; } = new(FletValueKind.Bool);

    public FletValueKind Kind { get; }

    public static FletValue FromInteger(long value) => new(FletValueKind.Integer, integer: value);

    public static FletValue FromBoolean(bool value) => value ? True : False;

    public static FletValue FromFloat(double value) => new(FletValueKind.Float, floatValue: value);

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

    public string NativeTypeName => Kind == FletValueKind.NativeObject
        ? _string!
        : throw new InvalidOperationException($"Expected NativeObject, found {Kind}.");

    public long AsNativeHandle() => Kind == FletValueKind.NativeObject
        ? _integer
        : throw new InvalidOperationException($"Expected NativeObject, found {Kind}.");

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

    public string ToDisplayString() => ToDisplayString(new HashSet<object>(ReferenceEqualityComparer.Instance));

    private string ToDisplayString(HashSet<object> visited) => Kind switch
    {
        FletValueKind.Null => "null",
        FletValueKind.Bool => _integer != 0 ? "true" : "false",
        FletValueKind.Integer => _integer.ToString(CultureInfo.InvariantCulture),
        FletValueKind.Float => _float.ToString("G", CultureInfo.InvariantCulture),
        FletValueKind.String => _string!,
        FletValueKind.NativeObject => $"<{_string} #{_integer}>",
        FletValueKind.Object => $"<{_object!.ClassDefinition.Name} #{_object.Identity}>",
        FletValueKind.List => FormatList(AsList(), visited),
        FletValueKind.Map => FormatMap(AsMap(), visited),
        _ => throw new InvalidOperationException($"Unknown Froglet value kind: {Kind}.")
    };

    public bool Equals(FletValue other)
    {
        if (Kind == other.Kind)
        {
            return Kind switch
            {
                FletValueKind.Null => true,
                FletValueKind.Bool => _integer == other._integer,
                FletValueKind.Integer => _integer == other._integer,
                FletValueKind.Float => _float.Equals(other._float),
                FletValueKind.String => string.Equals(_string, other._string, StringComparison.Ordinal),
                FletValueKind.NativeObject =>
                    _integer == other._integer && string.Equals(_string, other._string, StringComparison.Ordinal),
                FletValueKind.Object => ReferenceEquals(_object, other._object),
                FletValueKind.List or FletValueKind.Map => ReferenceEquals(_collection, other._collection),
                _ => false
            };
        }

        return IsNumber(Kind) && IsNumber(other.Kind) && AsFloat().Equals(other.AsFloat());
    }

    public override bool Equals(object? obj) => obj is FletValue other && Equals(other);

    public override int GetHashCode()
    {
        if (IsNumber(Kind))
            return AsFloat().GetHashCode();

        return Kind switch
        {
            FletValueKind.Null => 0,
            FletValueKind.Bool => HashCode.Combine(Kind, _integer),
            FletValueKind.String => StringComparer.Ordinal.GetHashCode(_string!),
            FletValueKind.NativeObject => HashCode.Combine(Kind, _integer, _string),
            FletValueKind.Object => unchecked((int)(_object!.Identity ^ (_object.Identity >> 32))),
            FletValueKind.List => StableIdentityHash(AsList().Identity),
            FletValueKind.Map => StableIdentityHash(AsMap().Identity),
            _ => 0
        };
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

    private static string FormatList(FletList value, HashSet<object> visited)
    {
        if (!visited.Add(value))
        {
            return "[...]";
        }

        string result = $"[{string.Join(", ", value.Values.Select(item => item.ToDisplayString(visited)))}]";
        visited.Remove(value);
        return result;
    }

    private static string FormatMap(FletMap value, HashSet<object> visited)
    {
        if (!visited.Add(value))
        {
            return "{...}";
        }

        string result = "{" + string.Join(", ", value.Entries.Select(entry =>
            $"{entry.Key.ToDisplayString(visited)}: {entry.Value.ToDisplayString(visited)}")) + "}";
        visited.Remove(value);
        return result;
    }

    private static bool IsNumber(FletValueKind kind) =>
        kind is FletValueKind.Integer or FletValueKind.Float;
}
