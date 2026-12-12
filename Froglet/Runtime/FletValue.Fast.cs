namespace Froglet.Runtime;

/// <summary>
/// Raw accessors for the virtual machine's fast path, which has already tested <see cref="Kind"/> and must not
/// pay for the same test twice.
/// </summary>
public readonly partial struct FletValue
{
    /// <summary>
    /// A Bool built in place rather than copied from <see cref="True"/> or <see cref="False"/>. The bits are the
    /// same, but the JIT can see that the reference slot is null, so storing it into the value stack needs no
    /// GC write barrier.
    /// </summary>
    internal static FletValue BooleanOf(bool value) => new(FletValueKind.Bool, bits: value ? 1 : 0);

    /// <summary>The payload word, read without a kind test. Only meaningful for a kind that stores one.</summary>
    internal long RawBits => _bits;

    /// <summary>The payload word as a double, read without a kind test. Only meaningful for a Float.</summary>
    internal double RawFloat => BitConverter.Int64BitsToDouble(_bits);

    /// <summary>The single managed slot, read without a kind test.</summary>
    internal object? RawReference => _reference;

    /// <summary>
    /// An index reference to <paramref name="collection"/>[<paramref name="index"/>] that allocates nothing.
    /// Only for a site where the store that consumes it is the only reader (see
    /// <see cref="FletReferenceKind.CompactIndex"/>): it is told apart from an ordinary index reference by its
    /// encoding, not by its target, so it must never be compared.
    /// </summary>
    internal static FletValue FromCompactIndexReference(object collection, long index) =>
        new(FletValueKind.Reference, bits: index, reference: collection,
            auxiliary: (byte)FletReferenceKind.CompactIndex);

    /// <summary>
    /// The text a fresh display context gives a top-level scalar, without building the context (a context and
    /// its cycle set were about a hundred bytes on every <c>str(Int)</c>). A scalar visits one element and
    /// appends one text: the same digits, words, or the string itself while it is within the character limit,
    /// which these always are except a long String, left to the context to truncate.
    /// </summary>
    private bool TryFormatTopLevelScalar([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text)
    {
        switch (Kind)
        {
            case FletValueKind.Null:
                text = "null";
                return true;
            case FletValueKind.Bool:
                text = _bits != 0 ? "true" : "false";
                return true;
            case FletValueKind.Integer:
                text = _bits.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return true;
            case FletValueKind.Float:
                text = FletFloatText.Shortest(FloatBits);
                return true;
            case FletValueKind.String
                when ReferenceText!.Length <= TopLevelStringLimit:
                text = ReferenceText;
                return true;
            default:
                text = null;
                return false;
        }
    }

    /// <summary>
    /// Whether no thread is displaying a value, so this one has no display context and a top-level scalar displays
    /// as <see cref="TryFormatTopLevelScalar"/> gives it: known without the thread-static read, which on every
    /// <c>str(Int)</c> of typed IL cost as much as the formatting. A thread's own display is counted before any of
    /// its code can run inside it.
    /// </summary>
    internal static bool NoDisplayUnderWay => Volatile.Read(ref _displaysUnderWay) == 0;

    /// <summary>The longest String a top-level display returns as it is (<see cref="TryFormatTopLevelScalar"/>).</summary>
    internal static int TopLevelStringLimit => FletValueDisplayContext.MaximumCharacters - "<output-limit>".Length;

    /// <summary>Whether this is a <see cref="FletReferenceKind.CompactIndex"/> reference.</summary>
    internal bool IsCompactIndexReference =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.CompactIndex;

    /// <summary>The collection a compact index reference points into, as the value it was read from.</summary>
    internal FletValue CompactIndexReceiver => _reference switch
    {
        FletList list => FromList(list),
        FletMap map => FromMap(map),
        FletDeque deque => FromDeque(deque),
        _ => throw new InvalidOperationException("Expected a compact index reference.")
    };
}
