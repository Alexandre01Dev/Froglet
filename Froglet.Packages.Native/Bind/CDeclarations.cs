namespace Froglet.Packages.Native.Bind;

/// <summary>A function of the headers, as clang declares it.</summary>
public sealed class CFunction
{
    public required string Name { get; init; }

    /// <summary>The function type clang prints: <c>int (const char *, sqlite3 **, int)</c>.</summary>
    public required string TypeSpelling { get; init; }

    public required string ResultSpelling { get; init; }

    public required List<(string Name, string TypeSpelling)> Parameters { get; init; }

    public bool IsVariadic { get; init; }

    /// <summary>Static or inline with a body: no symbol to link to, so the shim exports a wrapper.</summary>
    public bool NeedsWrapper { get; set; }

    /// <summary>A function-like macro a rule declared (<c>macro NAME(args): type</c>).</summary>
    public bool IsMacro { get; init; }

    public string? File { get; set; }

    /// <summary>The declaration as C writes it, for <c>// skipped:</c> lines.</summary>
    public string Declaration
    {
        get
        {
            // A function returning a function pointer: clang prints void (*(int))(char), C writes void (*name(int))(char).
            int returnsPointer = TypeSpelling.IndexOf("(*(", StringComparison.Ordinal);
            if (returnsPointer >= 0)
                return $"{TypeSpelling[..(returnsPointer + 2)]}{Name}{TypeSpelling[(returnsPointer + 2)..]}";
            int open = ParameterListStart(TypeSpelling);
            return open < 0
                ? $"{TypeSpelling} {Name}"
                : $"{TypeSpelling[..open].TrimEnd()} {Name}{TypeSpelling[open..]}";
        }
    }

    /// <summary>Where the last top-level parenthesised group (the parameter list) of a function type starts.</summary>
    public static int ParameterListStart(string functionType)
    {
        int depth = 0;
        for (int index = functionType.Length - 1; index >= 0; index--)
        {
            char c = functionType[index];
            if (c == ')')
                depth++;
            else if (c == '(' && --depth == 0)
                return index;
        }
        return -1;
    }
}

/// <summary>A named integer of the headers: an enumerator or an object-like macro.</summary>
public sealed class CConstant
{
    public required string Name { get; init; }

    /// <summary>Int32, UInt32, Int64, UInt64, Float, Float32, String or Pointer.</summary>
    public required string Type { get; init; }

    /// <summary>The value as Froglet writes the literal (<c>-1</c>, <c>0.5</c>, <c>"text"</c>).</summary>
    public required string Literal { get; init; }

    /// <summary>The value as C writes it in the ABI check (<c>-1LL</c>, <c>0.5</c>, …), or null when it cannot be asserted.</summary>
    public string? CLiteral { get; init; }

    /// <summary>Where it comes from: <c>enum sqlite_codes</c> or <c>#define</c>.</summary>
    public required string Origin { get; init; }

    /// <summary>For a string: its length in bytes, which the ABI check asserts with <c>sizeof</c>.</summary>
    public int? StringBytes { get; init; }
}

/// <summary>Something of the headers frog bind does not bind, and why: printed, never dropped silently.</summary>
public sealed record CSkipped(string Name, string Declaration, string Reason);

/// <summary>An enum of the headers.</summary>
public sealed class CEnum
{
    public required string Name { get; init; }

    public string? TypedefName { get; set; }

    public List<(string Name, long Value, bool Unsigned)> Constants { get; } = [];

    public string? File { get; set; }
}

/// <summary>Everything frog bind read from C headers.</summary>
public sealed class CHeaderModel
{
    public List<CFunction> Functions { get; } = [];

    public List<CRecord> Records { get; } = [];

    public List<CEnum> Enums { get; } = [];

    public List<CConstant> Constants { get; } = [];

    public List<CSkipped> Skipped { get; } = [];

    /// <summary>Object-like macros without a body (include guards and flags), counted, not listed.</summary>
    public int EmptyMacros { get; set; }

    public required CTypeResolver Types { get; init; }
}
