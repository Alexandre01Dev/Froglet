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
    Float64,
    /// <summary>
    /// C <c>void *</c>: an opaque address only a native function produces, held by Froglet as the built-in
    /// <c>Pointer</c> type — erased to its address as an <c>Int</c>, never dereferenced, never computed.
    /// </summary>
    Pointer,
    /// <summary>
    /// C <c>const char *</c>: a NUL-terminated UTF-8 string. Going in it is a copy of a Froglet <c>String</c>,
    /// valid for the duration of the call; coming back it is decoded into a new Froglet <c>String</c> at once.
    /// </summary>
    String
}

/// <summary>
/// How one Froglet parameter or return value crosses the C ABI: a scalar passed by value, a list of scalars
/// passed as a pointer to its first element followed by its element count (a <c>size_t</c>, or the integer its
/// <c>count</c> names), or a record passed and
/// returned by value as the C struct of its fields.
/// </summary>
/// <remarks>
/// Two qualifiers apply to the pointer-shaped types: <see cref="IsNullable"/> (<c>String?</c>, <c>Pointer?</c>:
/// <c>null</c> is C's <c>NULL</c>, both ways) and <see cref="IsReference"/> — a <c>ref</c> parameter, which is one
/// C pointer to the argument's storage: <c>ref x: Int32</c> is <c>int32_t *</c>, <c>ref p: Pointer?</c> is
/// <c>void **</c>, and <c>ref bytes: List&lt;UInt8&gt;</c> is <c>uint8_t *</c> — the elements without their count,
/// for a function that takes the count elsewhere, as zlib's <c>compress2(dest, &amp;destLen, ...)</c> does.
/// </remarks>
public readonly record struct FletExternType(FletExternScalar Scalar, bool IsList = false)
{
    /// <summary>Whether <c>null</c> crosses as <c>NULL</c>: <c>String?</c> and <c>Pointer?</c> only.</summary>
    public bool IsNullable { get; init; }

    /// <summary>
    /// Whether this is a <c>ref</c> parameter: one C pointer to a temporary holding the variable's value, written
    /// back when the call returns — or, for a list, to its elements.
    /// </summary>
    public bool IsReference { get; init; }

    /// <summary>
    /// The C integer a list's element count crosses as, written <c>bytes: List&lt;UInt8&gt; count UInt32</c>;
    /// <see cref="FletExternScalar.Void"/> for the default, <c>size_t</c>. A list longer than the count's type can
    /// hold is refused before the call (FLET2005), never cut short.
    /// </summary>
    public FletExternScalar CountScalar { get; init; }

    /// <summary>
    /// The C spelling of the count: the header's own type, so <c>count CULong</c> is <c>unsigned long</c> and not
    /// the fixed-width integer it has the size of; <c>size_t</c> by default.
    /// </summary>
    public string CountCName => WrittenCountCName ?? "size_t";

    // Null for the default count, so that default(FletExternType) is the same type as one spelled out.
    private string? WrittenCountCName { get; init; }

    /// <summary>The largest element count the count's C type holds.</summary>
    public long CountMaximum => CountScalar switch
    {
        FletExternScalar.Int8 => sbyte.MaxValue,
        FletExternScalar.UInt8 => byte.MaxValue,
        FletExternScalar.Int16 => short.MaxValue,
        FletExternScalar.UInt16 => ushort.MaxValue,
        FletExternScalar.Int32 => int.MaxValue,
        FletExternScalar.UInt32 => uint.MaxValue,
        _ => long.MaxValue
    };

    /// <summary>The fixed-width C spelling of the count's scalar (<c>uint8_t</c>), or <c>size_t</c>.</summary>
    public string CScalarNameOfCount => CountScalar == FletExternScalar.Void
        ? "size_t"
        : new FletExternType(CountScalar).CScalarName;

    /// <summary>The CLR type the count is passed as through an unmanaged function pointer.</summary>
    public Type CountClrType => CountScalar == FletExternScalar.Void
        ? typeof(nuint)
        : new FletExternType(CountScalar).ClrScalarType;

    /// <summary>
    /// This list with its count crossing as <paramref name="scalar"/>, spelled <paramref name="cName"/> in C.
    /// </summary>
    public FletExternType WithCount(FletExternScalar scalar, string cName) =>
        this with { CountScalar = scalar, WrittenCountCName = cName };

    /// <summary>Whether the C value is a pointer Froglet represents: a <c>Pointer</c> or a <c>String</c>.</summary>
    public bool IsPointerShaped => !IsList && !IsRecord &&
        Scalar is FletExternScalar.Pointer or FletExternScalar.String;

    /// <summary>
    /// Whether every backend can call this type the plain way — a scalar number or Bool by value — rather than
    /// through the marshalling the virtual machine shares with the typed IL tier.
    /// </summary>
    public bool IsPlainScalar => !IsList && !IsRecord && !IsReference && !IsPointerShaped;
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

    /// <summary>
    /// Two extern types are the same C type: the same scalar, list-ness, record, nullability, reference and count.
    /// </summary>
    public bool Equals(FletExternType other) =>
        Scalar == other.Scalar && IsList == other.IsList && _recordSlot == other._recordSlot &&
        IsNullable == other.IsNullable && IsReference == other.IsReference && CountScalar == other.CountScalar &&
        string.Equals(CountCName, other.CountCName, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Scalar, IsList, _recordSlot, IsNullable, IsReference, CountScalar, CountCName);

    /// <summary>The Froglet type this C type is written as in an extern declaration, without <c>ref</c>.</summary>
    public string FletTypeName => IsRecord
        ? _recordName!
        : IsList ? $"{FletTypeFacts.List}<{ScalarTypeName(Scalar)}>"
        : IsNullable ? $"{ScalarTypeName(Scalar)}?" : ScalarTypeName(Scalar);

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
        FletExternScalar.Pointer => "void *",
        FletExternScalar.String => "const char *",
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
        FletExternScalar.Pointer or FletExternScalar.String => typeof(nint),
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
        FletExternScalar.Pointer => FletTypeFacts.Pointer,
        FletExternScalar.String => FletTypeFacts.String,
        _ => throw new InvalidOperationException($"Unknown extern scalar '{scalar}'.")
    };

    /// <summary>
    /// Maps a written Froglet type to its C representation: the numeric types (with their aliases — <c>Int</c>
    /// is <c>Int64</c>, <c>Float</c> is <c>Float64</c>, <c>Byte</c> is <c>UInt8</c>), <c>Bool</c>, <c>Void</c>
    /// for a return, <c>List&lt;T&gt;</c> of any of those scalars, and <c>String</c>, <c>String?</c>,
    /// <c>Pointer</c> and <c>Pointer?</c>. No other nullable type has a C representation.
    /// </summary>
    public static bool TryFromFletTypeName(string? typeName, bool allowVoid, out FletExternType type)
    {
        type = default;
        if (typeName is null)
            return false;
        if (typeName.Length > 1 && typeName.EndsWith('?') && !FletTypeFacts.IsFunctionType(typeName))
        {
            string valueTypeName = typeName[..^1];
            if (valueTypeName is not (FletTypeFacts.String or FletTypeFacts.Pointer))
                return false;
            type = new FletExternType(valueTypeName == FletTypeFacts.String
                ? FletExternScalar.String
                : FletExternScalar.Pointer) { IsNullable = true };
            return true;
        }
        if (typeName == FletTypeFacts.String)
        {
            type = new FletExternType(FletExternScalar.String);
            return true;
        }
        if (typeName == FletTypeFacts.Pointer)
        {
            type = new FletExternType(FletExternScalar.Pointer);
            return true;
        }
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

    /// <summary>This type as a <c>ref</c> parameter: a C pointer to it, or to a list's elements.</summary>
    public FletExternType AsReference() => this with { IsReference = true };

    /// <inheritdoc />
    /// <remarks>The C parameter spelling: two parameters for a list, one pointer for a <c>ref</c>.</remarks>
    public override string ToString() => IsRecord
        ? $"struct {_recordName}"
        : IsReference ? PointerTo(CScalarName)
        : IsList ? $"{CScalarName} *, {CountCName}" : CScalarName;

    // `void *` becomes `void **`, `int32_t` becomes `int32_t *`.
    private static string PointerTo(string cType) => cType.EndsWith('*') ? cType + "*" : cType + " *";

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
/// <param name="FreeSymbol">
/// For a <c>String</c> result the library allocates and the caller owns — <c>... : String free "release"</c> —
/// the function of the same library that releases it, <c>void release(void *)</c>: each backend copies the
/// string, then passes the pointer to it exactly once. Null for a result the library keeps.
/// </param>
public sealed record FletExternFunction(
    string Name,
    string Library,
    string Symbol,
    IReadOnlyList<FletExternType> Parameters,
    FletExternType ReturnType,
    int SourceIndex,
    TextSpan Span,
    string? FreeSymbol = null)
{
    /// <summary>
    /// The language the extern binds besides C — <c>kotlin</c> or <c>swift</c> (FROGLET_SPEC.md §15.4.15) — whose glue
    /// Froglet generates and <see cref="Symbol"/> names; null for a C library.
    /// </summary>
    public string? ForeignLanguage { get; init; }

    /// <summary>The Kotlin class or the Swift type a foreign extern calls a static function of.</summary>
    public string? ForeignOwner { get; init; }

    /// <summary>The Kotlin method or Swift function a foreign extern calls: its <c>as</c> name, else its own.</summary>
    public string? ForeignMethod { get; init; }

    /// <summary>
    /// A Java method's JVM descriptor when its <c>as</c> names one (<c>as "abs(I)I"</c>: an Int crosses as an int);
    /// null when the Froglet types give it (<see cref="Compilation.Foreign.FletForeignLanguages.JavaDescriptor"/>).
    /// </summary>
    public string? ForeignDescriptor { get; init; }

        /// <summary>The parameters' names, which a Swift call writes as its argument labels.</summary>
    public IReadOnlyList<string> ParameterNames { get; init; } = [];

    /// <summary>The C prototype, written as a reader of the library's header would recognise it.</summary>
    public string CPrototype =>
        $"{CReturnTypeName} {Symbol}({(Parameters.Count == 0 ? "void" : string.Join(", ", Parameters))})";

    /// <summary>
    /// The C spelling of the result: an owned string is <c>char *</c>, since the caller frees it, a borrowed one
    /// <c>const char *</c>.
    /// </summary>
    public string CReturnTypeName => FreeSymbol is not null && ReturnType.Scalar == FletExternScalar.String
        ? "char *"
        : ReturnType.CScalarName;

    /// <summary>The prototype of the release function a <see cref="FreeSymbol"/> names.</summary>
    public string? CFreePrototype => FreeSymbol is null ? null : $"void {FreeSymbol}(void *)";

    /// <summary>Whether two declarations describe the same C function: same library, symbol and signature.</summary>
    internal bool HasSameSignature(FletExternFunction other) =>
        string.Equals(Symbol, other.Symbol, StringComparison.Ordinal) &&
        ReturnType == other.ReturnType &&
        Parameters.SequenceEqual(other.Parameters) &&
        string.Equals(FreeSymbol, other.FreeSymbol, StringComparison.Ordinal);
}
