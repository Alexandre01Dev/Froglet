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
}
