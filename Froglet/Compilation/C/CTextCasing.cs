using System.Globalization;
using System.Text;

namespace Froglet.Compilation.C;

/// <summary>
/// The case mappings <c>toUpper</c> and <c>toLower</c> apply natively, read from the .NET runtime the compiler
/// runs on — the same runtime whose <see cref="string.ToUpperInvariant"/> and
/// <see cref="string.ToLowerInvariant"/> the virtual machine calls.
/// </summary>
/// <remarks>
/// <para>
/// A table written by hand would agree with .NET on the code points somebody thought to test. Reading the
/// mapping of every code point from .NET itself makes the native result the virtual machine's by
/// construction. The tables are emitted only into a unit that calls one of the two members.
/// </para>
/// <para>
/// The runtime relies on one property of invariant casing, which is checked here rather than assumed: a code
/// point maps to one code point of the same UTF-16 length. If a .NET version ever broke that, the mapping
/// would be one the native runtime cannot apply, and the member is refused instead of emitted wrong.
/// </para>
/// </remarks>
internal static class CTextCasing
{
    private static readonly Lazy<string?> s_upper = new(() => Render("flet_case_upper", upper: true));
    private static readonly Lazy<string?> s_lower = new(() => Render("flet_case_lower", upper: false));

    /// <summary>The C name of a casing's FrogletCaseMap.</summary>
    internal static string MapName(bool upper) => upper ? "flet_case_upper" : "flet_case_lower";

    /// <summary>The C definition of a casing's tables, or null when .NET's mapping is one the runtime cannot apply.</summary>
    internal static string? Definition(bool upper) => upper ? s_upper.Value : s_lower.Value;

    /// <summary>Every code point the casing changes, with what it becomes; null when one changes length or plane.</summary>
    internal static List<(int Point, int Mapped)>? Mappings(bool upper)
    {
        List<(int, int)> mappings = [];
        for (int point = 0; point <= 0x10FFFF; point++)
        {
            if (point is >= 0xD800 and <= 0xDFFF)
                continue;
            string text = char.ConvertFromUtf32(point);
            string mapped = upper ? text.ToUpperInvariant() : text.ToLowerInvariant();
            if (string.Equals(text, mapped, StringComparison.Ordinal))
                continue;
            if (mapped.Length != text.Length || !Rune.TryGetRuneAt(mapped, 0, out Rune rune) ||
                (point > 0xFFFF) != (rune.Value > 0xFFFF))
                return null;
            mappings.Add((point, rune.Value));
        }
        return mappings;
    }

    private static string? Render(string name, bool upper)
    {
        if (Mappings(upper) is not { } mappings)
            return null;

        int[] latin1 = Enumerable.Range(0, 256).ToArray();
        foreach ((int point, int mapped) in mappings)
        {
            if (point <= 0xFF)
                latin1[point] = mapped;
        }

        // The rest as runs: a run is code points first, first + stride, ... that all move by the same delta.
        // Casing comes in such runs — a to z, and the alternating upper and lower pairs of Latin Extended —
        // so a few hundred cover every mapping .NET has.
        List<(int First, int Last, int Delta, int Stride)> runs = [];
        foreach ((int point, int mapped) in mappings.Where(mapping => mapping.Point > 0xFF))
        {
            int delta = mapped - point;
            if (runs.Count > 0)
            {
                (int first, int last, int runDelta, int stride) = runs[^1];
                if (runDelta == delta && (first == last ? point - last is 1 or 2 : point - last == stride))
                {
                    runs[^1] = (first, point, delta, first == last ? point - last : stride);
                    continue;
                }
            }
            runs.Add((point, point, delta, 1));
        }

        StringBuilder builder = new();
        builder.Append("FROGLET_MAYBE_UNUSED static const uint16_t ").Append(name).Append("_latin1[256] = {");
        for (int index = 0; index < 256; index++)
        {
            builder.Append(index % 16 == 0 ? "\n    " : " ");
            builder.Append(latin1[index].ToString(CultureInfo.InvariantCulture)).Append(',');
        }
        builder.AppendLine("\n};");
        builder.Append("FROGLET_MAYBE_UNUSED static const FrogletCaseRange ").Append(name).Append("_ranges[] = {");
        foreach ((int first, int last, int delta, int stride) in runs)
        {
            builder.Append("\n    { ").Append(first.ToString(CultureInfo.InvariantCulture)).Append(", ")
                .Append(last.ToString(CultureInfo.InvariantCulture)).Append(", ")
                .Append(delta.ToString(CultureInfo.InvariantCulture)).Append(", ")
                .Append(stride.ToString(CultureInfo.InvariantCulture)).Append(" },");
        }
        if (runs.Count == 0)
            builder.Append("\n    { 0, 0, 0, 1 },");
        builder.AppendLine("\n};");
        builder.Append("FROGLET_MAYBE_UNUSED static const FrogletCaseMap ").Append(name).Append(" = { ")
            .Append(name).Append("_latin1, ").Append(name).Append("_ranges, ")
            .Append(runs.Count.ToString(CultureInfo.InvariantCulture)).AppendLine(" };");
        return builder.ToString();
    }
}
