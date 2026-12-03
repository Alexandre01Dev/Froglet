# How it works, and why

The LZ4 block format as this package writes and reads it, what the decoder checks, and why LZ4.

## The format

A block is a series of **sequences**. Each sequence is:

| Part | Size | Meaning |
|---|---|---|
| token | 1 | high four bits: number of literal bytes; low four bits: match length minus 4 |
| more literal length | 0+ | present when the high four bits are 15: bytes are added until one is not 255 |
| literals | n | bytes copied to the output as they are |
| offset | 2 | little-endian; how far back in the output the match starts; never 0 |
| more match length | 0+ | present when the low four bits are 15: same rule |

A match copies bytes from the output already produced, and may overlap what it writes: offset 1 with length 20
repeats the last byte twenty times. The last sequence stops after its literals. The block does not record the
uncompressed length; the caller keeps it.

This is the format of "LZ4 Block Format Description" by Yann Collet (BSD 2-Clause). The code was written from
that description; none was taken from the reference implementation.

```froglet run
import lz4_block.{compress};

// Twenty 'a' and five 'b': one literal, a match that repeats it, then literals.
List<UInt8> source = [];
for (i in 0..20) {
    source.add(97);
}
for (i in 0..5) {
    source.add(98);
}
print(compress(source));
```

```output
[31, 97, 1, 0, 0, 80, 98, 98, 98, 98, 98]
```

## The compressor

A table of 4096 entries remembers the last position of each 4-byte sequence seen (indexed by a multiplicative
hash of the four bytes). At each position: look up the table; if the entry points at the same four bytes within
65 535 bytes, extend the match as far as it goes and emit a sequence; otherwise move on. While nothing matches,
the step grows slowly, so incompressible data costs less. The end-of-block rules the specification gives to
compressors are followed (the last five bytes are literals, the last match starts at least twelve bytes before
the end), so other LZ4 decoders accept the blocks.

It is the simple greedy scheme: one candidate per position, no lazy matching. It gives a little less than the
reference compressor and is short enough to run acceptably on a virtual machine.

## The decoder checks everything

`decompress(source, start, end, rawLength, output)` is given the uncompressed length and never appends more
than that. For each sequence, before copying anything:

- the token and every length byte must lie inside `[start, end)` (code -1 otherwise);
- the literal run must fit in what is left of the block (-2) and in what is left of `rawLength` (-3);
- the offset must be at least 1 and at most the bytes already produced (-4): a match cannot reach before the
  start of the output;
- the match must fit in what is left of `rawLength` (-3).

At the end the output must be exactly `rawLength` (-5). So a damaged or hostile block costs at most `rawLength`
bytes of output and one pass over the input, and success means the declared length was produced. The tests
truncate a block at every byte and corrupt it 400 times: the output never passes the declared length.

On an error `output` may hold a partial result; the caller discards it (`tryDecompress` does).

## Why LZ4

- **Byte-oriented**: no bit streams, so it can be written with integer arithmetic in a language without bit
  operators.
- **Small**: the decoder is about seventy lines, each length check visible. zstd adds Huffman and FSE entropy
  coding: better ratio, several thousand lines, bit-level decoding, and a much larger surface to defend.
- **The layers above do part of the entropy coder's job**: variable-length integers and deltas turn small
  numbers into single bytes and repeated values into runs before LZ4 sees them.

zstd was not implemented or measured here. On a simulated process history the whole chain (Fory, deltas, LZ4)
reaches 14 % of the raw size; LZ4 alone on Fory's output reaches 25 %.

## Limits and guarantees

- Round trip: `decompress(compress(x))` is `x`, for every input the tests try, including every literal and
  match length around the 15 and 270 thresholds.
- Blocks are raw LZ4 blocks, not `.lz4` frames. Interchange with the reference library is by specification; it
  was not run against it.
- Speed on the virtual machine (a Debug `frog`, a loaded shared VM, one run): compress 0.9 MB/s, decompress
  1.9 MB/s on record-like data. A 2 MB round trip took 1.2 s on the typed IL tier and 1.3 s as native C,
  compilation included.
- One block holds up to what a `List` holds; match offsets reach 65 535 bytes back, so redundancy further apart
  is not found.
