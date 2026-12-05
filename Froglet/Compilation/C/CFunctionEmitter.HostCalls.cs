using System.Globalization;
using System.Text;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// Calls into the host (<see cref="FletCCompiler.HostCalls"/>): a host function the C backend has no C
/// implementation of, called from a program that runs apart from its host — a game's native mod, in a confined
/// process — goes back to the host by name. The emitted code calls three functions the embedder defines, whose
/// prototypes are added to the unit:
/// <code>
/// FrogletValue froglet_host_call(const char *name, int32_t count, const FrogletValue *arguments, FrogletStatus *status);
/// void froglet_host_call_void(const char *name, int32_t count, const FrogletValue *arguments, FrogletStatus *status);
/// void froglet_host_flush(FrogletStatus *status);
/// </code>
/// <c>froglet_host_call</c> waits for the result. <c>froglet_host_call_void</c>, for a function whose result is
/// nothing, may queue the call: the embedder sends queued calls in order, at the latest at the next
/// <c>froglet_host_call</c>, at the next <c>print</c> (which flushes first, so printed lines follow the calls
/// before them) and at the end. A queued call's error is reported at that point.
/// <para>
/// Only values the two sides can exchange exactly cross: null, Bool, Int, Float and String, as arguments and as
/// results. A call that passes or expects anything else is left to the virtual machine (FLETC1502), as is
/// every host call when the option is off.
/// </para>
/// </summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>Whether host functions without a C implementation are called through the host (see above).</summary>
    internal bool HostCalls { get; init; }

    internal const string HostCallPrototypes =
        "FrogletValue froglet_host_call(const char *name, int32_t count, const FrogletValue *arguments, FrogletStatus *status);\n" +
        "void froglet_host_call_void(const char *name, int32_t count, const FrogletValue *arguments, FrogletStatus *status);\n" +
        "void froglet_host_flush(FrogletStatus *status);\n";

    private bool TryEmitHostCall(int index, string name, FlowState state, int depth, int arguments,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int first = depth - arguments;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        bool returnsNothing = pushed.IsNull || pushed.IsVoid;
        if (!returnsNothing && !CrossesExactly(pushed))
        {
            reason = HostCallRefused(name, $"its result is a '{pushed.DisplayName}'");
            return false;
        }

        List<string> values = [];
        for (int argument = 0; argument < arguments; argument++)
        {
            IlValueType source = Effective(state, first + argument);
            if (!source.IsNull && !CrossesExactly(source))
            {
                reason = HostCallRefused(name, $"argument {argument + 1} is a '{source.DisplayName}'");
                return false;
            }
            if (!TryPeek(state, first + argument, out string? raw, out reason) ||
                !TryConvert(raw!, source, IlValueType.Dynamic, out string? boxed, out reason))
                return false;
            values.Add(boxed!);
        }

        _unitDefinitions.TryAdd("froglet_host_call", HostCallPrototypes);
        string literal = CStringLiteral(name);
        string count = arguments.ToString(CultureInfo.InvariantCulture);
        string array = arguments == 0 ? "NULL" : $"(FrogletValue[]){{ {string.Join(", ", values)} }}";
        if (returnsNothing)
        {
            _body.Append("    froglet_host_call_void(").Append(literal).Append(", ").Append(count).Append(", ")
                .Append(array).AppendLine(", status);");
            EmitStatusCheck();
            return TryStore(index, first, "froglet_null()", pushed, owned: false, out reason);
        }
        return TryStoreOwnedCall(index, first, $"froglet_host_call({literal}, {count}, {array}, status)", out reason);
    }

    /// <summary>Before a print, in a program that calls its host: the queued calls go first.</summary>
    private void EmitHostFlushBeforePrint()
    {
        if (!HostCalls)
            return;
        _unitDefinitions.TryAdd("froglet_host_call", HostCallPrototypes);
        _body.AppendLine("    froglet_host_flush(status);");
        EmitStatusCheck();
    }

    /// <summary>null, Bool, Int, Float or String: the values a host call carries without loss.</summary>
    private bool CrossesExactly(IlValueType type) =>
        type.IsString || CValueModel.TryGetCType(module, type) is "bool" or "int64_t" or "double";

    private static FletCFallbackReason HostCallRefused(string name, string why) => new(
        "FLETC1502",
        $"The host function '{name}' cannot be called from native code: {why}, and a call into the host carries " +
        "only null, Bool, Int, Float and String.");

    private static string CStringLiteral(string text)
    {
        StringBuilder literal = new("\"");
        foreach (byte value in Encoding.UTF8.GetBytes(text))
        {
            if (value is >= 0x20 and < 0x7F && value != (byte)'"' && value != (byte)'\\' && value != (byte)'?')
                literal.Append((char)value);
            else
                literal.Append('\\').Append(Convert.ToString(value, 8).PadLeft(3, '0'));
        }
        return literal.Append('"').ToString();
    }
}
