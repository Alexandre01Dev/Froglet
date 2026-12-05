using System.Text.RegularExpressions;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Packages.Native.Bind;

/// <summary>A handle of the binding: <c>handle Name close release</c>.</summary>
public sealed record PlannedHandle(string Name, string CType, string Close);

/// <summary>A constant of the binding: <c>const NAME: Type = literal</c>, and what the ABI check asserts.</summary>
public sealed record PlannedConstant(string Name, string Type, string Literal, string? CheckExpression, string? Comment);

/// <summary>A record of scalars crossing by value, and the C struct it must match.</summary>
public sealed record PlannedRecord(string Name, string CSpelling, IReadOnlyList<(string Field, string CField, string Type)> Fields);

/// <summary>One function of the binding, as its extern block declares it.</summary>
public sealed class PlannedFunction
{
    public required string FrogletName { get; init; }

    /// <summary>The C symbol the library exports (the shim's wrapper when there is one).</summary>
    public required string Symbol { get; init; }

    public required IReadOnlyList<string> Parameters { get; init; }

    public string? Result { get; init; }

    public string? Free { get; init; }

    public string? Comment { get; init; }

    /// <summary>The library whose block declares it: the binding's, or its shim's.</summary>
    public required string Library { get; init; }

    /// <summary>The header function the ABI check compares with <see cref="CheckType"/>, if any.</summary>
    public string? CheckName { get; init; }

    public string? CheckType { get; init; }

    /// <summary>The shim's C or C++ definition of <see cref="Symbol"/>, when the shim exports it.</summary>
    public string? Shim { get; init; }

    public string Line()
    {
        string line = $"fun {FrogletName}({string.Join(", ", Parameters)})";
        if (Result is not null)
            line += ": " + Result;
        if (Symbol != FrogletName)
            line += $" as \"{Symbol}\"";
        if (Free is not null)
            line += $" free \"{Free}\"";
        return line;
    }
}

/// <summary>Everything frog bind decided: what the raw file, the shim, the ABI check and bind.rules say.</summary>
public sealed class BindPlan
{
    public required FrogBindSettings Settings { get; init; }

    public List<PlannedHandle> Handles { get; } = [];

    public List<PlannedConstant> Constants { get; } = [];

    public List<PlannedRecord> Records { get; } = [];

    public List<PlannedFunction> Functions { get; } = [];

    public List<CSkipped> Skipped { get; } = [];

    /// <summary>Lines of bind.rules syntax, each with a <c># why</c>, written commented below the marker.</summary>
    public List<string> Decisions { get; } = [];

    /// <summary>C scalar spellings the binding relies on, with the Froglet type each must match.</summary>
    public SortedDictionary<string, string> ScalarSpellings { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The enum types among <see cref="ScalarSpellings"/>, and the record fields of an enum type (<c>struct.field</c>):
    /// the compiler picks an enum's signedness (unsigned when no value is negative), so only its width is asserted;
    /// each of its values is asserted as a constant.
    /// </summary>
    public HashSet<string> Enumerations { get; } = new(StringComparer.Ordinal);

    /// <summary>The shim's C or C++ text before its functions (includes, the implementation macro), or null for no shim.</summary>
    public string? ShimPrologue { get; set; }

    /// <summary>The library the shim builds: the binding's own library (header-only, C++), or <c>&lt;lib&gt;_shim</c>.</summary>
    public string? ShimLibrary { get; set; }

    public int EmptyMacros { get; set; }

    /// <summary>The facade stub's body, below its import line.</summary>
    public string FacadeBody { get; set; } = "";

    /// <summary>Notes printed by the command (not written to a file): what the author should look at.</summary>
    public List<string> Notes { get; } = [];
}

/// <summary>Naming helpers shared by the planners.</summary>
public static partial class BindNames
{
    private static readonly HashSet<string> Contextual = new(StringComparer.Ordinal)
    {
        "handle", "close", "free", "record", "match", "newtype", "extern", "async", "await", "yield", "type", "with",
        "when", "where", "spawn", "worker", "it", "self", "default", "new", "operator", "unit", "platform"
    };

    /// <summary>A Froglet name for a C parameter or field: keywords get a trailing underscore, an empty one a number.</summary>
    public static string Parameter(string name, int position, ISet<string> taken)
    {
        string candidate = name.Length == 0 ? $"arg{position + 1}" : name.TrimStart('_');
        if (candidate.Length == 0 || !char.IsLetter(candidate[0]))
            candidate = "p" + candidate;
        if (SyntaxFacts.GetKeywordKind(candidate) != SyntaxKind.IdentifierToken || Contextual.Contains(candidate) ||
            FletTypeFacts.IsBuiltIn(candidate))
            candidate += "_";
        string unique = candidate;
        for (int index = 2; !taken.Add(unique); index++)
            unique = candidate + index;
        return unique;
    }

    /// <summary>PascalCase of a C name, without the first matching prefix: <c>sqlite3_stmt</c> → <c>Stmt</c> with prefix <c>sqlite3_</c>.</summary>
    public static string TypeName(string cName, IEnumerable<string> prefixes)
    {
        string name = cName;
        foreach (string prefix in prefixes)
        {
            if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[prefix.Length..];
                break;
            }
        }
        string pascal = string.Concat(Words(name).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        if (pascal.Length == 0 || !char.IsLetter(pascal[0]))
            pascal = "C" + pascal;
        if (FletTypeFacts.IsBuiltIn(pascal) || pascal is "Disposable" or "Error" or "Result" or "Option" or "Object" or "Any")
            pascal += "Handle";
        return pascal;
    }

    /// <summary>The words of a C name: split at underscores and at lower-to-upper case changes.</summary>
    public static IEnumerable<string> Words(string name) =>
        WordSplit().Split(name).Where(word => word.Length > 0);

    [GeneratedRegex(@"_+|(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordSplit();

    private static readonly string[] CloseWords = ["close", "free", "destroy", "finalize", "release", "delete", "unref"];
    private static readonly string[] OwnerWords = ["new", "create", "open", "alloc", "init", "dup", "clone"];

    /// <summary>Whether a function name says it releases what it is given (<c>sqlite3_finalize</c>, <c>gzclose</c>).</summary>
    public static string? CloseWord(string function) =>
        Words(function).Select(word => word.ToLowerInvariant())
            .Select(word => CloseWords.FirstOrDefault(close => word == close || word.EndsWith(close, StringComparison.Ordinal)))
            .FirstOrDefault(found => found is not null);

    /// <summary>
    /// The release word of a function that releases a <paramref name="record"/>: a close word followed by nothing but
    /// a version (<c>sqlite3_close_v2</c>) or the record's own words (<c>SDL_DestroyWindow</c> for <c>SDL_Window</c>),
    /// so that <c>sqlite3_db_release_memory</c>, which releases something else, is not one.
    /// </summary>
    public static string? ReleaseWord(string function, string record)
    {
        List<string> words = Words(function).Select(word => word.ToLowerInvariant()).ToList();
        HashSet<string> own = Words(record).Select(word => word.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        for (int index = words.Count - 1; index >= 0; index--)
        {
            string word = words[index];
            if (CloseWords.FirstOrDefault(close => word == close || word.EndsWith(close, StringComparison.Ordinal)) is { } close)
                return close;
            if (!own.Contains(word) && !Version().IsMatch(word))
                return null;
        }
        return null;
    }

    [GeneratedRegex(@"^v\d+$")]
    private static partial Regex Version();

    /// <summary>Whether a function name says its result is new and the caller's (<c>sqlite3_open</c>, <c>xml_dup</c>).</summary>
    public static string? OwnerWord(string function) =>
        Words(function).Select(word => word.ToLowerInvariant())
            .Select(word => OwnerWords.FirstOrDefault(owner => word == owner || word.StartsWith(owner, StringComparison.Ordinal) ||
                                                              word.EndsWith(owner, StringComparison.Ordinal)))
            .FirstOrDefault(found => found is not null);

    /// <summary>The C type Froglet's backends use for a scalar (what a record's struct is made of).</summary>
    public static string CTypeOf(string scalar) => scalar switch
    {
        "Bool" => "bool",
        "Int8" => "int8_t",
        "Int16" => "int16_t",
        "Int32" => "int32_t",
        "Int64" or "Int" => "int64_t",
        "UInt8" or "Byte" => "uint8_t",
        "UInt16" => "uint16_t",
        "UInt32" => "uint32_t",
        "UInt64" => "uint64_t",
        "CLong" => "long",
        "CULong" => "unsigned long",
        "Float32" => "float",
        _ => "double"
    };
}
