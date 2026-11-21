using System.Runtime.CompilerServices;

namespace Froglet.Runtime;

/// <summary>
/// The one hash arithmetic of Froglet values: deterministic, so a value hashes the same in every process.
/// </summary>
/// <remarks>
/// <para>
/// .NET's <see cref="HashCode"/> and its ordinal string hash are seeded per process. That is harmless for a table
/// that iterates in insertion order, and fatal for one that iterates in hash order: a <c>PersistentMap</c> would list
/// its keys differently on every run, and a corpus or a replay would stop being reproducible. Every hash a Froglet
/// value reports is therefore built here, from fixed constants.
/// </para>
/// <para>
/// The trade is resistance to hash flooding, which seeded hashes exist to provide. Froglet's tables hold game state
/// built by the program itself, not keys chosen by an adversary over a network, so determinism is the better side
/// of that trade. A host that feeds untrusted keys into a Map should know it.
/// </para>
/// </remarks>
internal static class FletHashing
{
    private const uint FnvOffset = 2166136261;
    private const uint FnvPrime = 16777619;

    /// <summary>FNV-1a over the UTF-16 code units, finalised; ordinal like Froglet string equality.</summary>
    public static int String(string value)
    {
        uint hash = FnvOffset;
        foreach (char character in value)
        {
            hash = (hash ^ (byte)character) * FnvPrime;
            hash = (hash ^ (byte)(character >> 8)) * FnvPrime;
        }
        return (int)Finalize(hash);
    }

    /// <summary>Folds one more hash into an accumulated one; order matters, as in a record's fields.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Combine(int accumulated, int next)
    {
        uint value = (uint)accumulated ^ ((uint)next + 0x9E3779B9 + ((uint)accumulated << 6) + ((uint)accumulated >> 2));
        return (int)value;
    }

    /// <summary>The seed a combined hash starts from, per kind, so two kinds with the same children differ.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Seed(FletValueKind kind) => (int)Finalize(0x51ED270Bu + (uint)kind);

    /// <summary>
    /// MurmurHash3's finaliser. Tables apply it before splitting a hash into bits, because a number hashes through
    /// its Float bits and every small Int therefore has zero low bits.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Finalize(uint hash)
    {
        hash ^= hash >> 16;
        hash *= 0x85EBCA6B;
        hash ^= hash >> 13;
        hash *= 0xC2B2AE35;
        hash ^= hash >> 16;
        return hash;
    }
}
