# Examples of `lz4_block`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `fun errorText(code: Int): String`

<!-- lz4_block/lz4_block.flet:20 -->
```froglet run
import lz4_block.{compress, decompress, tryDecompress, errorText};

print(errorText(-4));   // a match offset is zero or reaches before the start of the output
```

```output
a match offset is zero or reaches before the start of the output
```

## `fun compress(source: List<UInt8>): List<UInt8>`

<!-- lz4_block/lz4_block.flet:50 -->
```froglet run
import lz4_block.{compress, decompress, tryDecompress, errorText};

List<UInt8> source = [];
for (i in 0..100) {
    source.add(7);
}
List<UInt8> block = compress(source);
print(block.length < 20);   // true
```

```output
true
```

## `fun decompress(source: List<UInt8>, start: Int, end: Int, rawLength: Int, output: List<UInt8>): Int`

<!-- lz4_block/lz4_block.flet:148 -->
```froglet run
import lz4_block.{compress, decompress, tryDecompress, errorText};

List<UInt8> source = [];
for (i in 0..100) {
    source.add(7);
}
List<UInt8> block = compress(source);
List<UInt8> back = [];
print(decompress(block, 0, block.length, 100, back), back.length);   // 0 100
```

```output
0 100
```

## `fun tryDecompress(source: List<UInt8>, rawLength: Int): Result<List<UInt8>, Error>`

<!-- lz4_block/lz4_block.flet:246 -->
```froglet run
import lz4_block.{compress, decompress, tryDecompress, errorText};

List<UInt8> source = [1, 2, 3, 4, 5];
List<UInt8> block = compress(source);
print(tryDecompress(block, 5));   // Ok([1, 2, 3, 4, 5])
print(tryDecompress(block, 9));   // Err(Error(Lz4Error): the output is shorter than the declared length)
```

```output
Ok([1, 2, 3, 4, 5])
Err(Error(Lz4Error): the output is shorter than the declared length)
```
