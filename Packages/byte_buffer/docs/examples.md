# Examples of `byte_buffer`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `class ByteWriter`

<!-- byte_buffer/byte_buffer.flet:18 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.u8(7);
writer.u16(513);
print(writer.bytes);   // [7, 1, 2]
```

```output
[7, 1, 2]
```

## `fun length(): Int`

<!-- byte_buffer/byte_buffer.flet:30 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.u32(1);
print(writer.length());   // 4
```

```output
4
```

## `fun u8(value: Int)`

<!-- byte_buffer/byte_buffer.flet:41 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.u8(255);
print(writer.bytes);   // [255]
```

```output
[255]
```

## `fun u16(value: Int)`

<!-- byte_buffer/byte_buffer.flet:53 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.u16(258);
print(writer.bytes);   // [2, 1]
```

```output
[2, 1]
```

## `fun u32(value: Int)`

<!-- byte_buffer/byte_buffer.flet:67 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.u32(16909060);
print(writer.bytes);   // [4, 3, 2, 1]
```

```output
[4, 3, 2, 1]
```

## `fun varUInt(value: Int)`

<!-- byte_buffer/byte_buffer.flet:88 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.varUInt(5);
writer.varUInt(300);
print(writer.bytes);   // [5, 172, 2]
```

```output
[5, 172, 2]
```

## `fun varInt(value: Int)`

<!-- byte_buffer/byte_buffer.flet:109 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.varInt(-3);
writer.varInt(3);
print(writer.bytes);   // [5, 6]
```

```output
[5, 6]
```

## `fun f64(value: Float)`

<!-- byte_buffer/byte_buffer.flet:145 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
writer.f64(1.5);
print(writer.bytes);   // [0, 0, 0, 0, 0, 0, 248, 63]
```

```output
[0, 0, 0, 0, 0, 0, 248, 63]
```

## `fun raw(source: List<UInt8>)`

<!-- byte_buffer/byte_buffer.flet:158 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
List<UInt8> source = [1, 2, 3];
writer.raw(source);
print(writer.bytes);   // [1, 2, 3]
```

```output
[1, 2, 3]
```

## `fun block(source: List<UInt8>)`

<!-- byte_buffer/byte_buffer.flet:173 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

var writer = ByteWriter();
List<UInt8> source = [1, 2, 3];
writer.block(source);
print(writer.bytes);   // [3, 1, 2, 3]
```

```output
[3, 1, 2, 3]
```

## `class ByteReader`

<!-- byte_buffer/byte_buffer.flet:190 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [7, 1, 2];
var reader = ByteReader(bytes);
print(reader.readU8(), reader.readU16(), reader.finished());   // 7 513 true
```

```output
7 513 true
```

## `init(bytes: List<UInt8>)`

<!-- byte_buffer/byte_buffer.flet:207 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [7, 1, 2];
var reader = ByteReader(bytes);
print(reader.remaining());   // 3
```

```output
3
```

## `init slice(bytes: List<UInt8>, start: Int, end: Int)`

<!-- byte_buffer/byte_buffer.flet:220 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [9, 9, 5, 9];
var reader = ByteReader.slice(bytes, 2, 3);
print(reader.readU8(), reader.finished());   // 5 true
```

```output
5 true
```

## `fun remaining(): Int`

<!-- byte_buffer/byte_buffer.flet:238 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [7, 1, 2];
var reader = ByteReader(bytes);
reader.readU8();
print(reader.remaining());   // 2
```

```output
2
```

## `fun finished(): Bool`

<!-- byte_buffer/byte_buffer.flet:250 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [7];
var reader = ByteReader(bytes);
print(reader.finished());   // false
reader.readU8();
print(reader.finished());   // true
reader.readU8();
print(reader.finished(), reader.failed);   // false true
```

```output
false
true
false true
```

## `fun readU8(): Int`

<!-- byte_buffer/byte_buffer.flet:265 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [200];
var reader = ByteReader(bytes);
print(reader.readU8());   // 200
```

```output
200
```

## `fun readU16(): Int`

<!-- byte_buffer/byte_buffer.flet:282 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [2, 1];
var reader = ByteReader(bytes);
print(reader.readU16());   // 258
```

```output
258
```

## `fun readU32(): Int`

<!-- byte_buffer/byte_buffer.flet:299 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [4, 3, 2, 1];
var reader = ByteReader(bytes);
print(reader.readU32());   // 16909060
```

```output
16909060
```

## `fun readVarUInt(): Int`

<!-- byte_buffer/byte_buffer.flet:319 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [172, 2];
var reader = ByteReader(bytes);
print(reader.readVarUInt());   // 300
```

```output
300
```

## `fun readVarInt(): Int`

<!-- byte_buffer/byte_buffer.flet:351 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [5, 6];
var reader = ByteReader(bytes);
print(reader.readVarInt(), reader.readVarInt());   // -3 3
```

```output
-3 3
```

## `fun readF64(): Float`

<!-- byte_buffer/byte_buffer.flet:398 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [0, 0, 0, 0, 0, 0, 248, 63];
var reader = ByteReader(bytes);
print(reader.readF64());   // 1.5
```

```output
1.5
```

## `fun readRaw(count: Int): List<UInt8>`

<!-- byte_buffer/byte_buffer.flet:414 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [1, 2, 3, 4];
var reader = ByteReader(bytes);
print(reader.readRaw(3), reader.remaining());   // [1, 2, 3] 1
```

```output
[1, 2, 3] 1
```

## `fun readBlock(): List<UInt8>`

<!-- byte_buffer/byte_buffer.flet:436 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [3, 1, 2, 3];
var reader = ByteReader(bytes);
print(reader.readBlock());   // [1, 2, 3]
```

```output
[1, 2, 3]
```

## `fun skip(count: Int)`

<!-- byte_buffer/byte_buffer.flet:448 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [1, 2, 3];
var reader = ByteReader(bytes);
reader.skip(2);
print(reader.readU8());   // 3
```

```output
3
```

## `fun adler32(bytes: List<UInt8>, start: Int, end: Int): Int`

<!-- byte_buffer/byte_buffer.flet:465 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

List<UInt8> bytes = [97, 98, 99];
print(adler32(bytes, 0, 3));   // 38600999
```

```output
38600999
```

## `fun floatParts(value: Float): List<Int>`

<!-- byte_buffer/byte_buffer.flet:493 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

print(floatParts(1.5));   // [0, 1073217536]
```

```output
[0, 1073217536]
```

## `fun floatFromParts(low: Int, high: Int): Float`

<!-- byte_buffer/byte_buffer.flet:554 -->
```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};

print(floatFromParts(0, 1073217536));   // 1.5
```

```output
1.5
```
