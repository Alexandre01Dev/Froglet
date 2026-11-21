using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.Il;

namespace Froglet.LanguageServer.Mcp.Explain;

/// <summary>
/// Every diagnostic code Froglet can report, read from the compiler itself rather than from a list someone
/// has to keep up to date.
/// </summary>
/// <remarks>
/// A code is born as a string literal (<c>"FLET1202"</c>) or as the start of one (<c>$"FLET2005: …"</c>), and
/// every literal of an assembly sits in its user-string heap. Reading that heap from the loaded
/// assemblies — Froglet for the compiler, the runtime and the C backend, this one for the language
/// server's <c>FROG…</c> codes — gives the complete set, in a single-file <c>frog</c> as in a build, and it
/// cannot fall behind. IL-tier codes come from <see cref="FletIlSupportMatrix"/>, which names them.
/// </remarks>
public static partial class CompilerCodeIndex
{
    private static readonly Lazy<IReadOnlyList<string>> Codes = new(Scan);

    [GeneratedRegex(@"^(FLETC|FLET|FROG)[0-9]{4}(?=$|:)", RegexOptions.CultureInvariant)]
    private static partial Regex CodeAtStart();

    /// <summary>The codes, sorted.</summary>
    public static IReadOnlyList<string> All => Codes.Value;

    /// <summary>
    /// <c>flet1202</c>, <c>FLET1202</c> and <c>1202</c> all mean FLET1202; <c>il1401</c> means FLETIL1401,
    /// <c>c1501</c> FLETC1501. Null when the text cannot be a code.
    /// </summary>
    public static string? Normalize(string text)
    {
        string code = text.Trim().ToUpperInvariant();
        if (code.Length > 0 && code.All(char.IsAsciiDigit))
            code = "FLET" + code;
        else if (code.StartsWith("IL", StringComparison.Ordinal) ||
                 (code.StartsWith('C') && code.Length > 1 && char.IsAsciiDigit(code[1])))
            code = "FLET" + code;
        return code.Length >= 7 && code.All(char.IsAsciiLetterOrDigit) &&
               (code.StartsWith("FLET", StringComparison.Ordinal) || code.StartsWith("FROG", StringComparison.Ordinal))
            ? code
            : null;
    }

    /// <summary>Known codes one character away from <paramref name="code"/>, for a typo.</summary>
    public static IReadOnlyList<string> Near(string code, IReadOnlyList<string> known) => known
        .Where(candidate => candidate.Length == code.Length &&
                            candidate.Zip(code).Count(pair => pair.First != pair.Second) == 1)
        .Take(5)
        .ToArray();

    private static IReadOnlyList<string> Scan()
    {
        SortedSet<string> found = new(StringComparer.Ordinal);
        foreach (Assembly assembly in new[] { typeof(FletCompilation).Assembly, typeof(CompilerCodeIndex).Assembly })
        {
            foreach (string literal in UserStrings(assembly))
            {
                Match match = CodeAtStart().Match(literal);
                if (match.Success)
                    found.Add(match.Value);
            }
        }
        foreach (FletIlSupportEntry entry in FletIlSupportMatrix.Entries)
            found.Add(entry.Id);
        return found.ToArray();
    }

    private static unsafe IEnumerable<string> UserStrings(Assembly assembly)
    {
        if (!assembly.TryGetRawMetadata(out byte* blob, out int length))
            return [];
        MetadataReader reader = new(blob, length);
        List<string> strings = [];
        UserStringHandle handle = MetadataTokens.UserStringHandle(1);
        int heapSize = reader.GetHeapSize(HeapIndex.UserString);
        while (!handle.IsNil && MetadataTokens.GetHeapOffset(handle) < heapSize)
        {
            strings.Add(reader.GetUserString(handle));
            handle = reader.GetNextHandle(handle);
        }
        return strings;
    }
}
