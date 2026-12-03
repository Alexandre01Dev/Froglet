# lz4_block

The LZ4 block format in plain Froglet: `compress`, and a decoder that checks every length it reads.

```froglet run
import lz4_block.{compress, decompress, errorText};

List<UInt8> source = [];
for (i in 0..1000) {
    source.add(i % 10);
}
List<UInt8> block = compress(source);
print(source.length, "bytes became", block.length);

List<UInt8> back = [];
Int code = decompress(block, 0, block.length, source.length, back);
print(code, back.length, back[999]);

// A damaged block is an error, never a wrong or oversized output.
List<UInt8> damaged = block[0:block.length - 3];
List<UInt8> output = [];
print(errorText(decompress(damaged, 0, damaged.length, source.length, output)));
```

```output
1000 bytes became 23
0 1000 9
a literal run is longer than the block
```

## Install

```sh
frog add lz4_block
```

## What it gives

| Function | Does |
|---|---|
| `compress(source)` | one LZ4 block holding `source` |
| `decompress(source, start, end, rawLength, output)` | appends exactly `rawLength` bytes to `output`; 0, or a negative code |
| `tryDecompress(source, rawLength)` | the same as a `Result<List<UInt8>, Error>` |
| `errorText(code)` | what a code means |

A block does not record its uncompressed length: keep it beside the block and pass it back as `rawLength`. The
decoder never appends more than `rawLength` bytes, and succeeds only if the block decodes to exactly that many.

## Format and origin

Raw LZ4 blocks, as described in "LZ4 Block Format Description" by Yann Collet
(<https://github.com/lz4/lz4/blob/dev/doc/lz4_Block_format.md>, BSD 2-Clause). The code was written from that
description; nothing was copied from the reference implementation. Blocks are interchangeable with other LZ4
libraries' block functions (`LZ4_compress_default` / `LZ4_decompress_safe`), not with the LZ4 *frame* format
(`.lz4` files), which wraps blocks in a header this package does not write. That interchange has not been run against
the reference library here: the tests cover round trips and a hand-assembled block.

The compressor is the simple greedy one (a 4096-entry table of 4-byte sequences): fast to run on a virtual
machine, a little below the reference compressor's ratio.
