using System.Text;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// How a typed Froglet value becomes a C type, and the identifiers the emitted C uses.
/// </summary>
/// <remarks>
/// The mapping goes through <see cref="FletNumericType"/>'s own description of a number — its bit width,
/// whether it is an integer, whether it is signed — and never through <c>IlValueType.ClrType</c>. That
/// distinction is the point of this file. The typed IR was built for the IL tier and names its types with
/// <see cref="Type"/>, which is a .NET concept; the numeric facts beside it are backend-neutral, so the C
/// backend reads those and treats the CLR type as nothing more than a discriminator it never emits.
/// </remarks>
internal static class CTypeNames
{
    /// <summary>
    /// The unit's own name for a native function: its prototype binds this name to the library's symbol with an
    /// assembler label (<c>FROGLET_EXTERN_SYMBOL</c>), so the declaration never meets a system header's — the
    /// unit includes libc's, and <c>getenv</c> returning <c>const char *</c> or <c>strlen</c> returning
    /// <c>uint64_t</c> would otherwise be conflicting redeclarations of functions it already declares.
    /// </summary>
    internal static string ExternName(string symbol) => $"flet_extern_{symbol}";

    /// <summary>The C type for a typed value, or <see langword="null"/> when there is no scalar for it.</summary>
    internal static string? TryGetScalarType(IlValueType type)
    {
        if (type.IsReference || type.IsDynamic || type.IsString || type.IsNull)
            return null;
        if (type.IsBoolean)
            return "bool";
        if (type.IsVoid)
            return "void";
        if (type.NumericType is not { } numeric)
            return null;

        return numeric switch
        {
            { IsInteger: true, IsSigned: true } => $"int{numeric.BitWidth}_t",
            { IsInteger: true } => $"uint{numeric.BitWidth}_t",
            { BitWidth: 32 } => "float",
            { BitWidth: 64 } => "double",
            _ => null
        };
    }

    /// <summary>
    /// The suffix the runtime helpers are named with, so <c>froglet_add_i64</c> is reached from a type rather
    /// than from a table that could fall out of step with the header.
    /// </summary>
    internal static string? TryGetHelperSuffix(IlValueType type)
    {
        if (type.NumericType is not { } numeric)
            return null;

        return numeric switch
        {
            { IsInteger: true, IsSigned: true } => $"i{numeric.BitWidth}",
            { IsInteger: true } => $"u{numeric.BitWidth}",
            { BitWidth: 32 } => "f32",
            { BitWidth: 64 } => "f64",
            _ => null
        };
    }

    /// <summary>
    /// A C identifier for a Froglet function. The function id is part of the name because Froglet permits
    /// names a C identifier cannot carry, and because two functions may sanitise to the same text.
    /// </summary>
    internal static string FunctionName(string frogletName, int functionId)
    {
        StringBuilder builder = new("flet_", frogletName.Length + 12);
        foreach (char character in frogletName)
        {
            builder.Append(char.IsAsciiLetterOrDigit(character) ? character : '_');
        }
        // A function named like one of the unit's numbered tables — `check` was `flet_check_0`, the first type
        // check's table, and the unit did not compile — gets one more '_': ids are unique, so nothing else collides.
        if (ReservedTablePrefixes.Contains(builder.ToString(5, builder.Length - 5)))
            builder.Append('_');

        return builder.Append('_').Append(functionId).ToString();
    }

    /// <summary>The <c>flet_&lt;prefix&gt;_&lt;n&gt;</c> names the emitted unit gives its tables and types.</summary>
    private static readonly HashSet<string> ReservedTablePrefixes = new(StringComparer.Ordinal)
    {
        "record", "struct", "class", "text", "list", "map", "enum", "result", "check", "function", "signature",
        "invoke", "typed", "case", "box", "contract"
    };

    /// <summary>The C local holding a local slot.</summary>
    internal static string LocalName(int slot) => $"v{slot}";

    /// <summary>The C variable holding global <paramref name="index"/> in a program unit.</summary>
    internal static string GlobalName(int index) => $"flet_g{index}";

    /// <summary>The cell of a global a closure captures: the global's value lives there, not in its variable.</summary>
    internal static string GlobalCellName(int index) => $"flet_gc{index}";

    /// <summary>
    /// The C local holding one operand-stack slot. A stack slot is named by its depth *and* its type, because
    /// the same depth carries different types on different paths through a function and a union would make
    /// the emitted C unreadable for no gain — the compiler coalesces the unused ones.
    /// </summary>
    /// <param name="depth">The operand-stack depth this slot holds.</param>
    /// <param name="cType">The C type of the value, which is part of the name.</param>
    /// <param name="owned">
    /// Whether this slot holds a reference count of its own. Owning and borrowing slots are deliberately
    /// different variables: a borrowed one must never be released, an owning one must always be, and
    /// deciding which at the epilogue would mean knowing which path reached it. Separate names make the
    /// question disappear — every <c>s</c> is released and no <c>b</c> ever is.
    /// </param>
    internal static string StackName(int depth, string cType, bool owned = true) =>
        $"{(owned ? 's' : 'b')}{depth}_{cType.Replace("_t", string.Empty, StringComparison.Ordinal).Replace(" *", "_p", StringComparison.Ordinal)}";
}
