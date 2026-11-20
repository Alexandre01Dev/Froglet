using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Bytecode;

/// <summary>The C scalar an extern parameter, list element or return value crosses the boundary as.</summary>
public enum FletExternScalar : byte
{
    /// <summary>No value; only valid as a return type.</summary>
    Void,
    /// <summary>C <c>bool</c> (one byte, 0 or 1).</summary>
    Bool,
    /// <summary>C <c>int8_t</c>.</summary>
    Int8,
    /// <summary>C <c>int16_t</c>.</summary>
    Int16,
    /// <summary>C <c>int32_t</c>.</summary>
    Int32,
    /// <summary>C <c>int64_t</c>.</summary>
    Int64,
    /// <summary>C <c>uint8_t</c>.</summary>
    UInt8,
    /// <summary>C <c>uint16_t</c>.</summary>
    UInt16,
    /// <summary>C <c>uint32_t</c>.</summary>
    UInt32,
    /// <summary>C <c>uint64_t</c>.</summary>
    UInt64,
    /// <summary>C <c>float</c>.</summary>
    Float32,
    /// <summary>C <c>double</c>.</summary>
    Float64
}

/// <summary>
/// How one Froglet parameter or return value crosses the C ABI: a scalar passed by value, a list of scalars
/// passed as a pointer to its first element followed by a <c>size_t</c> element count, or a record passed and
/// returned by value as the C struct of its fields.
/// </summary>
public readonly record struct FletExternType(FletExternScalar Scalar, bool IsList = false)
{
    // The record's id plus one, so the default value of this struct is a scalar rather than record 0.
    private readonly int _recordSlot;
    private readonly FletExternScalar[]? _recordFields;
    private readonly string? _recordName;

    private FletExternType(int recordId, string recordName, FletExternScalar[] fields)
        : this(FletExternScalar.Void)
    {
        _recordSlot = recordId + 1;
        _recordName = recordName;
        _recordFields = fields;
    }

    /// <summary>
    /// A record crossing by value as a C struct whose members are its fields, in declaration order, each the
    /// C type of its scalar — exactly the struct a C library would declare for it.
    /// </summary>
    public static FletExternType Record(int recordId, string recordName, IReadOnlyList<FletExternScalar> fields)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(recordId);
        ArgumentException.ThrowIfNullOrWhiteSpace(recordName);
        ArgumentNullException.ThrowIfNull(fields);
        return new FletExternType(recordId, recordName, fields.ToArray());
    }

    /// <summary>Whether this is a record passed by value.</summary>
    public bool IsRecord => _recordSlot > 0;

    /// <summary>The record's id in its module, or -1.</summary>
    public int RecordId => _recordSlot - 1;

    /// <summary>The record's Froglet name, for a record.</summary>
    public string? RecordName => _recordName;

    /// <summary>The C scalar of each field, in declaration order, for a record.</summary>
    public IReadOnlyList<FletExternScalar> RecordFields => _recordFields ?? [];

    /// <summary>Two extern types are the same C type: the same scalar, list-ness and record.</summary>
    public bool Equals(FletExternType other) =>
        Scalar == other.Scalar && IsList == other.IsList && _recordSlot == other._recordSlot;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Scalar, IsList, _recordSlot);

    /// <summary>The Froglet type this C type is written as in an extern declaration.</summary>
    public string FletTypeName => IsRecord
        ? _recordName!
        : IsList ? $"{FletTypeFacts.List}<{ScalarTypeName(Scalar)}>" : ScalarTypeName(Scalar);

    /// <summary>The C spelling of the scalar (the element type for a list).</summary>
    public string CScalarName => Scalar switch
    {
        FletExternScalar.Void => "void",
        FletExternScalar.Bool => "bool",
        FletExternScalar.Int8 => "int8_t",
        FletExternScalar.Int16 => "int16_t",
        FletExternScalar.Int32 => "int32_t",
        FletExternScalar.Int64 => "int64_t",
        FletExternScalar.UInt8 => "uint8_t",
        FletExternScalar.UInt16 => "uint16_t",
        FletExternScalar.UInt32 => "uint32_t",
        FletExternScalar.UInt64 => "uint64_t",
        FletExternScalar.Float32 => "float",
        FletExternScalar.Float64 => "double",
        _ => throw new InvalidOperationException($"Unknown extern scalar '{Scalar}'.")
    };

    /// <summary>
    /// The CLR type this scalar is passed as through an unmanaged function pointer. <c>bool</c> travels as a
    /// <see cref="byte"/>: a CLR <see cref="bool"/> is not blittable, and a C <c>bool</c> is one byte.
    /// </summary>
    public Type ClrScalarType => Scalar switch
    {
        FletExternScalar.Void => typeof(void),
        FletExternScalar.Bool => typeof(byte),
        FletExternScalar.Int8 => typeof(sbyte),
        FletExternScalar.Int16 => typeof(short),
        FletExternScalar.Int32 => typeof(int),
        FletExternScalar.Int64 => typeof(long),
        FletExternScalar.UInt8 => typeof(byte),
        FletExternScalar.UInt16 => typeof(ushort),
        FletExternScalar.UInt32 => typeof(uint),
        FletExternScalar.UInt64 => typeof(ulong),
        FletExternScalar.Float32 => typeof(float),
        FletExternScalar.Float64 => typeof(double),
        _ => throw new InvalidOperationException($"Unknown extern scalar '{Scalar}'.")
    };

    /// <summary>Whether the scalar is a floating-point type.</summary>
    public bool IsFloatingPoint => Scalar is FletExternScalar.Float32 or FletExternScalar.Float64;

    /// <summary>The size in bytes of one scalar.</summary>
    public int ScalarSize => Scalar switch
    {
        FletExternScalar.Void => 0,
        FletExternScalar.Bool or FletExternScalar.Int8 or FletExternScalar.UInt8 => 1,
        FletExternScalar.Int16 or FletExternScalar.UInt16 => 2,
        FletExternScalar.Int32 or FletExternScalar.UInt32 or FletExternScalar.Float32 => 4,
        _ => 8
    };

    /// <summary>The canonical Froglet name of a scalar.</summary>
    public static string ScalarTypeName(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Void => FletTypeFacts.Void,
        FletExternScalar.Bool => FletTypeFacts.Bool,
        FletExternScalar.Int8 => FletTypeFacts.Int8,
        FletExternScalar.Int16 => FletTypeFacts.Int16,
        FletExternScalar.Int32 => FletTypeFacts.Int32,
        FletExternScalar.Int64 => FletTypeFacts.Int64,
        FletExternScalar.UInt8 => FletTypeFacts.UInt8,
        FletExternScalar.UInt16 => FletTypeFacts.UInt16,
        FletExternScalar.UInt32 => FletTypeFacts.UInt32,
        FletExternScalar.UInt64 => FletTypeFacts.UInt64,
        FletExternScalar.Float32 => FletTypeFacts.Float32,
        FletExternScalar.Float64 => FletTypeFacts.Float64,
        _ => throw new InvalidOperationException($"Unknown extern scalar '{scalar}'.")
    };

    /// <summary>
    /// Maps a written Froglet type to its C representation: the numeric types (with their aliases — <c>Int</c>
    /// is <c>Int64</c>, <c>Float</c> is <c>Float64</c>, <c>Byte</c> is <c>UInt8</c>), <c>Bool</c>, <c>Void</c>
    /// for a return, and <c>List&lt;T&gt;</c> of any of those scalars.
    /// </summary>
    public static bool TryFromFletTypeName(string? typeName, bool allowVoid, out FletExternType type)
    {
        type = default;
        if (typeName is null)
            return false;
        if (FletTypeFacts.TryGetListElementType(typeName, out string elementTypeName))
        {
            if (!TryMapScalar(elementTypeName, out FletExternScalar element) || element == FletExternScalar.Void)
                return false;
            type = new FletExternType(element, IsList: true);
            return true;
        }

        if (!TryMapScalar(typeName, out FletExternScalar scalar) || (scalar == FletExternScalar.Void && !allowVoid))
            return false;
        type = new FletExternType(scalar);
        return true;
    }

    private static bool TryMapScalar(string typeName, out FletExternScalar scalar)
    {
        scalar = FletExternScalar.Void;
        if (typeName == FletTypeFacts.Void)
            return true;
        if (typeName == FletTypeFacts.Bool)
        {
            scalar = FletExternScalar.Bool;
            return true;
        }
        if (!FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numeric) || numeric is null)
            return false;
        Type clr = numeric.ClrType;
        scalar = clr == typeof(sbyte) ? FletExternScalar.Int8
            : clr == typeof(short) ? FletExternScalar.Int16
            : clr == typeof(int) ? FletExternScalar.Int32
            : clr == typeof(long) ? FletExternScalar.Int64
            : clr == typeof(byte) ? FletExternScalar.UInt8
            : clr == typeof(ushort) ? FletExternScalar.UInt16
            : clr == typeof(uint) ? FletExternScalar.UInt32
            : clr == typeof(ulong) ? FletExternScalar.UInt64
            : clr == typeof(float) ? FletExternScalar.Float32
            : clr == typeof(double) ? FletExternScalar.Float64
            : FletExternScalar.Void;
        return scalar != FletExternScalar.Void;
    }

    /// <inheritdoc />
    public override string ToString() => IsRecord
        ? $"struct {_recordName}"
        : IsList ? $"{CScalarName} *, size_t" : CScalarName;

    /// <summary>The C scalar spelling of one record field.</summary>
    public static string CScalarNameOf(FletExternScalar scalar) => new FletExternType(scalar).CScalarName;
}

/// <summary>
/// A function implemented by a native library and called through the C ABI, declared in Froglet with
/// <c>extern "library" fun name(parameters): Return</c>.
/// </summary>
/// <param name="Name">The Froglet name of the declaration.</param>
/// <param name="Library">The library as written: a logical name such as <c>m</c>, or a file path.</param>
/// <param name="Symbol">The exported C symbol.</param>
/// <param name="Parameters">The C type of each Froglet parameter, in order.</param>
/// <param name="ReturnType">The C return type.</param>
/// <param name="SourceIndex">The module source the declaration is written in, for relative library paths.</param>
/// <param name="Span">The declaration, for runtime errors.</param>
public sealed record FletExternFunction(
    string Name,
    string Library,
    string Symbol,
    IReadOnlyList<FletExternType> Parameters,
    FletExternType ReturnType,
    int SourceIndex,
    TextSpan Span)
{
    /// <summary>The C prototype, written as a reader of the library's header would recognise it.</summary>
    public string CPrototype =>
        $"{ReturnType.CScalarName} {Symbol}({(Parameters.Count == 0 ? "void" : string.Join(", ", Parameters))})";

    /// <summary>Whether two declarations describe the same C function: same library, symbol and signature.</summary>
    internal bool HasSameSignature(FletExternFunction other) =>
        string.Equals(Symbol, other.Symbol, StringComparison.Ordinal) &&
        ReturnType == other.ReturnType &&
        Parameters.SequenceEqual(other.Parameters);
}
