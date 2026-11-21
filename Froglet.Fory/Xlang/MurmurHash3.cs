using System.Buffers.Binary;
using System.Numerics;

namespace Froglet.Fory.Xlang;

/// <summary>
/// MurmurHash3 x64 128-bit (Austin Appleby's public-domain algorithm), the hash the Fory specification names for
/// TypeDef identities, meta strings and struct fingerprints. Written from the algorithm's description; the tests
/// check it against the published reference vectors.
/// </summary>
public static class MurmurHash3
{
    private const ulong C1 = 0x87c37b91114253d5UL;
    private const ulong C2 = 0x4cf5ad432745937fUL;

    /// <summary>Hashes <paramref name="data"/> and returns both 64-bit lanes (h1 is lane 0).</summary>
    public static (ulong H1, ulong H2) Hash128(ReadOnlySpan<byte> data, ulong seed)
    {
        ulong h1 = seed;
        ulong h2 = seed;
        int blocks = data.Length / 16;
        for (int block = 0; block < blocks; block++)
        {
            ulong k1 = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(block * 16, 8));
            ulong k2 = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(block * 16 + 8, 8));

            k1 *= C1;
            k1 = BitOperations.RotateLeft(k1, 31);
            k1 *= C2;
            h1 ^= k1;
            h1 = BitOperations.RotateLeft(h1, 27);
            h1 += h2;
            h1 = h1 * 5 + 0x52dce729;

            k2 *= C2;
            k2 = BitOperations.RotateLeft(k2, 33);
            k2 *= C1;
            h2 ^= k2;
            h2 = BitOperations.RotateLeft(h2, 31);
            h2 += h1;
            h2 = h2 * 5 + 0x38495ab5;
        }

        ReadOnlySpan<byte> tail = data[(blocks * 16)..];
        ulong t1 = 0;
        ulong t2 = 0;
        for (int index = tail.Length - 1; index >= 8; index--)
            t2 = (t2 << 8) | tail[index];
        for (int index = Math.Min(tail.Length, 8) - 1; index >= 0; index--)
            t1 = (t1 << 8) | tail[index];
        if (tail.Length > 8)
        {
            t2 *= C2;
            t2 = BitOperations.RotateLeft(t2, 33);
            t2 *= C1;
            h2 ^= t2;
        }
        if (tail.Length > 0)
        {
            t1 *= C1;
            t1 = BitOperations.RotateLeft(t1, 31);
            t1 *= C2;
            h1 ^= t1;
        }

        h1 ^= (ulong)data.Length;
        h2 ^= (ulong)data.Length;
        h1 += h2;
        h2 += h1;
        h1 = Mix(h1);
        h2 = Mix(h2);
        h1 += h2;
        h2 += h1;
        return (h1, h2);
    }

    private static ulong Mix(ulong k)
    {
        k ^= k >> 33;
        k *= 0xff51afd7ed558ccdUL;
        k ^= k >> 33;
        k *= 0xc4ceb9fe1a85ec53UL;
        k ^= k >> 33;
        return k;
    }
}
