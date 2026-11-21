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
