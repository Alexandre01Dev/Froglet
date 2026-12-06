using System.Text.RegularExpressions;

namespace Froglet.Packages.Native.Bind;

/// <summary>What a C (or C++) type is, as far as crossing into Froglet is concerned.</summary>
public enum CTypeKind
{
    Void,
    /// <summary>A number or a bool: <see cref="CType.Scalar"/> names its Froglet type.</summary>
    Scalar,
    Pointer,
    /// <summary>A struct or union, by value; <see cref="CType.Record"/> says which.</summary>
    Record,
    /// <summary>A function or a pointer to one: a callback, which Froglet cannot pass yet.</summary>
    Function,
    Array,
    /// <summary>A type frog bind cannot map; <see cref="CType.Reason"/> says why.</summary>
    Unsupported
}

/// <summary>A resolved C type: its spelling in the header and the structure frog bind maps.</summary>
public sealed class CType
{
    public required CTypeKind Kind { get; init; }

    /// <summary>The type as the header writes it (<c>const sqlite3_int64 *</c>): valid C where the header is included.</summary>
    public required string Spelling { get; init; }

    /// <summary>Whether the type itself is const-qualified (for a pointee: the pointer points to const).</summary>
    public bool IsConst { get; init; }

    /// <summary>The Froglet scalar type: Int8 … UInt64, CLong, CULong, Float32, Float or Bool.</summary>
    public string? Scalar { get; init; }

    /// <summary>For a scalar, the name the C side spells it with after typedefs frog bind stops at (<c>size_t</c>, <c>long</c>).</summary>
    public string? ScalarSpelling { get; init; }

    /// <summary>A <c>size_t</c>, or a typedef of it (<c>z_size_t</c>): the count a list crosses with.</summary>
    public bool IsSize { get; init; }

    /// <summary>A plain, signed or unsigned <c>char</c>: the element of a C string or a byte buffer.</summary>
    public bool IsCharacter { get; init; }

    /// <summary>Plain <c>char</c> (neither signed nor unsigned): the element of a C string, not of a byte buffer.</summary>
    public bool IsPlainChar { get; init; }

    /// <summary>An enum type, which crosses as its 32-bit integer.</summary>
    public bool IsEnum { get; init; }

    public CType? Pointee { get; init; }

    public CRecord? Record { get; init; }

    public string? Reason { get; init; }

    public bool IsVoidPointer => Kind == CTypeKind.Pointer && Pointee!.Kind == CTypeKind.Void;

    /// <summary>The pointer depth: <c>T **</c> is 2.</summary>
    public int Depth => Kind == CTypeKind.Pointer ? 1 + Pointee!.Depth : 0;

    /// <summary>The innermost pointee of a pointer chain, or the type itself.</summary>
    public CType Innermost => Kind == CTypeKind.Pointer ? Pointee!.Innermost : this;

    public override string ToString() => Spelling;
}

/// <summary>A struct or union of the headers.</summary>
public sealed class CRecord
{
    public required string Id { get; init; }

    /// <summary>The tag (<c>sqlite3</c> for <c>struct sqlite3</c>), or empty for an anonymous one.</summary>
    public required string Tag { get; set; }

    /// <summary>The typedef naming it, if any (the first one seen).</summary>
    public string? TypedefName { get; set; }

    public bool IsUnion { get; set; }

    /// <summary>Whether the headers define it: an incomplete struct is opaque, a handle candidate.</summary>
    public bool IsComplete { get; set; }

    public bool HasBitFields { get; set; }

    public List<(string Name, string TypeSpelling)> RawFields { get; } = [];

    public List<(string Name, CType Type)> Fields { get; } = [];

    public string? File { get; set; }

    /// <summary>Whether the record is one of the library's own (in its headers, or named with its prefix).</summary>
    public bool IsOwn { get; set; }

    /// <summary>The name rules and comments use: the typedef when there is one, else the tag.</summary>
    public string Name => TypedefName ?? Tag;

    /// <summary>The C type name: the typedef, else <c>struct tag</c>.</summary>
    public string CSpelling => TypedefName ?? (IsUnion ? "union " : "struct ") + Tag;

    public bool Matches(string name) => name == Tag || name == TypedefName || name == "struct " + Tag;

    public override string ToString() => CSpelling;
}

/// <summary>
/// Turns the type strings clang prints (<c>qualType</c>) into <see cref="CType"/>s, following the headers' typedefs
/// down to the C types whose width Froglet knows — but stopping at the fixed-width and size names
/// (<c>int64_t</c>, <c>size_t</c>), so that <c>int64_t</c> is <c>Int64</c> on every platform while <c>long</c>
/// is <c>CLong</c>.
/// </summary>
public sealed partial class CTypeResolver
{
    private readonly Dictionary<string, string> _typedefs;
    private readonly Dictionary<string, CRecord> _recordsByTypedef;
    private readonly Dictionary<string, CRecord> _recordsByTag;
    private readonly HashSet<string> _enumTags;
    private readonly HashSet<string> _enumTypedefs;

    public CTypeResolver(
        Dictionary<string, string> typedefs,
        Dictionary<string, CRecord> recordsByTypedef,
        Dictionary<string, CRecord> recordsByTag,
        HashSet<string> enumTags,
        HashSet<string> enumTypedefs)
    {
        _typedefs = typedefs;
        _recordsByTypedef = recordsByTypedef;
        _recordsByTag = recordsByTag;
        _enumTags = enumTags;
        _enumTypedefs = enumTypedefs;
    }

    /// <summary>The fixed-width and size names frog bind maps without looking through them.</summary>
    public static readonly IReadOnlyDictionary<string, string> KnownNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["int8_t"] = "Int8", ["int16_t"] = "Int16", ["int32_t"] = "Int32", ["int64_t"] = "Int64",
        ["uint8_t"] = "UInt8", ["uint16_t"] = "UInt16", ["uint32_t"] = "UInt32", ["uint64_t"] = "UInt64",
        ["size_t"] = "UInt64", ["ssize_t"] = "Int64", ["ptrdiff_t"] = "Int64", ["intptr_t"] = "Int64",
        ["uintptr_t"] = "UInt64", ["bool"] = "Bool", ["_Bool"] = "Bool"
    };

    private static readonly HashSet<string> Qualifiers = new(StringComparer.Ordinal)
    {
        "const", "volatile", "restrict", "__restrict", "__restrict__", "_Nonnull", "_Nullable", "_Null_unspecified",
        "__unaligned"
    };

    public CType Resolve(string spelling) => Resolve(spelling.Trim(), 0);

    private CType Resolve(string spelling, int depth)
    {
        string text = StripAttributes(spelling).Trim();
        if (depth > 32)
            return Unsupported(spelling, "typedefs nest too deeply");
        if (text.Contains("va_list", StringComparison.Ordinal))
            return Unsupported(spelling, "a va_list");
        if (text.Contains('(') || text.Contains('^'))
            return new CType { Kind = CTypeKind.Function, Spelling = spelling };
        if (text.EndsWith(']'))
            return new CType { Kind = CTypeKind.Array, Spelling = spelling, Reason = "an array" };

        // Peel the outermost pointer: whatever follows the last '*' qualifies the pointer itself.
        int star = text.LastIndexOf('*');
        if (star >= 0)
        {
            string after = text[(star + 1)..].Trim();
            if (after.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(Qualifiers.Contains))
            {
                CType pointee = Resolve(text[..star].TrimEnd(), depth);
                return new CType
                {
                    Kind = CTypeKind.Pointer,
                    Spelling = spelling,
                    Pointee = pointee,
                    IsConst = after.Split(' ').Contains("const")
                };
            }
        }

        List<string> words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool isConst = words.Contains("const");
        words.RemoveAll(Qualifiers.Contains);
        if (words.Count == 0)
            return Unsupported(spelling, "no type");
        if (words[0] == "_Atomic")
            return Unsupported(spelling, "an atomic type");

        if (words[0] is "struct" or "union" && words.Count == 2)
        {
            if (_recordsByTag.TryGetValue(words[1], out CRecord? record))
                return new CType { Kind = CTypeKind.Record, Spelling = spelling, Record = record, IsConst = isConst };
            return Unsupported(spelling, "a struct the headers never declare");
        }
        if (words[0] == "enum" && words.Count == 2)
            return EnumType(spelling, isConst);

        if (words.Count == 1)
        {
            string name = words[0].StartsWith("std::", StringComparison.Ordinal) ? words[0][5..] : words[0];
            if (name == "void")
                return new CType { Kind = CTypeKind.Void, Spelling = spelling, IsConst = isConst };
            if (KnownNames.TryGetValue(name, out string? known))
                return new CType
                {
                    Kind = CTypeKind.Scalar, Spelling = spelling, Scalar = known, ScalarSpelling = name, IsConst = isConst, IsSize = name == "size_t"
                };
            if (_recordsByTypedef.TryGetValue(name, out CRecord? record))
                return new CType { Kind = CTypeKind.Record, Spelling = spelling, Record = record, IsConst = isConst };
            if (_enumTypedefs.Contains(name))
                return EnumType(spelling, isConst);
            if (_typedefs.TryGetValue(name, out string? underlying))
            {
                CType resolved = Resolve(underlying, depth + 1);
                return Respell(resolved, spelling, isConst);
            }
        }

        return Builtin(spelling, words, isConst);
    }

    private CType EnumType(string spelling, bool isConst) =>
        new() { Kind = CTypeKind.Scalar, Spelling = spelling, Scalar = "Int32", ScalarSpelling = StripConst(spelling), IsEnum = true, IsConst = isConst };

    /// <summary>The type a typedef stands for, spelled with the typedef's name.</summary>
    private static CType Respell(CType resolved, string spelling, bool isConst) => new()
    {
        Kind = resolved.Kind,
        Spelling = spelling,
        IsConst = isConst || resolved.IsConst,
        Scalar = resolved.Scalar,
        ScalarSpelling = resolved.Kind == CTypeKind.Scalar ? StripConst(spelling) : resolved.ScalarSpelling,
        IsCharacter = resolved.IsCharacter,
        IsPlainChar = resolved.IsPlainChar,
        IsEnum = resolved.IsEnum,
        IsSize = resolved.IsSize,
        Pointee = resolved.Pointee,
        Record = resolved.Record,
        Reason = resolved.Reason
    };

    private static string StripConst(string spelling) =>
        string.Join(' ', spelling.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => !Qualifiers.Contains(word)));

    private static CType Builtin(string spelling, List<string> words, bool isConst)
    {
        bool unsigned = words.Remove("unsigned");
        bool signed = words.Remove("signed");
        int longs = words.RemoveAll(word => word == "long");
        bool isShort = words.Remove("short");
        bool isChar = words.Remove("char");
        bool isInt = words.Remove("int");
        bool isFloat = words.Remove("float");
        bool isDouble = words.Remove("double");
        if (words.Count > 0)
            return Unsupported(spelling, $"'{string.Join(' ', words)}' is not a type frog bind knows");
        string canonical = string.Join(' ', new[]
        {
            unsigned ? "unsigned" : signed ? "signed" : null,
            isShort ? "short" : null,
            longs == 2 ? "long long" : longs == 1 ? "long" : null,
            isChar ? "char" : null,
            isFloat ? "float" : null,
            isDouble ? "double" : null,
            isInt && !isShort && longs == 0 ? "int" : null
        }.Where(word => word is not null));
        if (canonical.Length == 0)
            canonical = "int";
        if (isFloat)
            return Scalar(spelling, "Float32", "float", isConst, false);
        if (isDouble)
            return longs > 0 ? Unsupported(spelling, "long double has no Froglet type") : Scalar(spelling, "Float", "double", isConst, false);
        if (isChar)
        {
            CType character = Scalar(spelling, unsigned ? "UInt8" : "Int8", canonical, isConst, true);
            return unsigned || signed ? character : new CType
            {
                Kind = character.Kind, Spelling = spelling, Scalar = character.Scalar, ScalarSpelling = canonical, IsConst = isConst,
                IsCharacter = true, IsPlainChar = true
            };
        }
        if (isShort)
            return Scalar(spelling, unsigned ? "UInt16" : "Int16", canonical, isConst, false);
        if (longs == 2)
            return Scalar(spelling, unsigned ? "UInt64" : "Int64", canonical, isConst, false);
        if (longs == 1)
            return Scalar(spelling, unsigned ? "CULong" : "CLong", canonical, isConst, false);
        return Scalar(spelling, unsigned ? "UInt32" : "Int32", canonical, isConst, false);
    }

    private static CType Scalar(string spelling, string scalar, string scalarSpelling, bool isConst, bool character) => new()
    {
        Kind = CTypeKind.Scalar,
        Spelling = spelling,
        Scalar = scalar,
        ScalarSpelling = scalarSpelling,
        IsConst = isConst,
        IsCharacter = character
    };

    private static CType Unsupported(string spelling, string reason) =>
        new() { Kind = CTypeKind.Unsupported, Spelling = spelling, Reason = reason };

    private static string StripAttributes(string text) => AttributePattern().Replace(text, "");

    // One level of parentheses inside: __attribute__((aligned(8))).
    [GeneratedRegex(@"__attribute__\s*\(\((?:[^()]|\([^()]*\))*\)\)")]
    private static partial Regex AttributePattern();

    /// <summary>The C width, in bytes, frog bind asserts for a Froglet scalar; 0 for <c>CLong</c>/<c>CULong</c>.</summary>
    public static int WidthOf(string scalar) => scalar switch
    {
        "Bool" or "Int8" or "UInt8" => 1,
        "Int16" or "UInt16" => 2,
        "Int32" or "UInt32" or "Float32" => 4,
        "CLong" or "CULong" => 0,
        _ => 8
    };

    public static bool IsSigned(string scalar) => scalar is "Int8" or "Int16" or "Int32" or "Int64" or "CLong";

    public static bool IsFloating(string scalar) => scalar is "Float32" or "Float";
}
