namespace Froglet.Compilation.C;

/// <summary>
/// Why a function could not be emitted as C, as a structured code rather than a boolean.
/// </summary>
/// <remarks>
/// <para>
/// The C backend refuses a whole function rather than emitting part of it, exactly as the typed IL tier does,
/// and for the same reason: a function half in C and half interpreted would need the two to agree on the
/// representation of every live value at the boundary, which is a larger problem than either backend.
/// </para>
/// <para>
/// The codes are their own range, FLETC15xx, and deliberately not shared with the IL tier's FLETIL14xx. The
/// two backends support different subsets and will for a long time — the IL tier handles records and closures
/// today, where C handles scalars — so one code meaning "unsupported" for both would say nothing useful about
/// either. What is shared is the support level in <c>FletIlSupportMatrix</c>, which is documented as
/// cross-backend.
/// </para>
/// </remarks>
public sealed record FletCFallbackReason(string Code, string Message)
{
    /// <summary>
    /// Where the emitter stopped — the function, the instruction and its opcode, and the source offset — when
    /// the refusal came from emitting one instruction. Not part of <see cref="ToString"/>, so reasons that differ
    /// only by place still read (and group) as one.
    /// </summary>
    public string? Where { get; init; }

    /// <summary>The source offset of the instruction the emitter stopped at, or -1.</summary>
    public int SourceOffset { get; init; } = -1;

    /// <summary>Which source file of the module <see cref="SourceOffset"/> is in: 0 for the entry file.</summary>
    public int SourceIndex { get; init; }

    /// <summary>The Froglet function the emitter stopped in, or null.</summary>
    public string? FunctionName { get; init; }

    /// <summary>A value whose type the C backend has no representation for yet.</summary>
    internal static FletCFallbackReason UnsupportedType(string displayName, string where) => new(
        "FLETC1501",
        $"The C backend has no representation for '{displayName}' ({where}); scalars only for now.");

    /// <summary>An opcode the C backend does not emit yet.</summary>
    internal static FletCFallbackReason UnsupportedOpCode(Bytecode.OpCode opCode) => new(
        "FLETC1502",
        $"The C backend does not emit '{opCode}' yet.");

    /// <summary>The typed lowering itself refused the function, so there is nothing to emit from.</summary>
    internal static FletCFallbackReason LoweringRefused(string message) => new(
        "FLETC1503",
        $"The typed lowering refused this function, so no C could be emitted: {message}");

    /// <summary>A stack shape the emitter cannot name a C local for.</summary>
    internal static FletCFallbackReason UnexpectedStack(string message) => new(
        "FLETC1504",
        $"The operand stack reached a shape the C emitter cannot name: {message}");

    /// <inheritdoc />
    public override string ToString() => $"[{Code}] {Message}";
}
