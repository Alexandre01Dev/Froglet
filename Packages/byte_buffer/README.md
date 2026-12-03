# byte_buffer

Bytes in and out of a `List<UInt8>`, in plain Froglet: fixed-width little-endian integers, variable-length integers
in the Apache Fory XLang encodings (VAR_UINT64, and VARINT64 with ZigZag), 64-bit floats, length-prefixed byte
strings, and the Adler-32 checksum.

```froglet run
import byte_buffer.{ByteWriter, ByteReader, adler32};

var writer = ByteWriter();
writer.varInt(-3);
writer.varUInt(300);
writer.f64(1.5);
print(writer.bytes);

var reader = ByteReader(writer.bytes);
print(reader.readVarInt(), reader.readVarUInt(), reader.readF64(), reader.finished());
print(adler32(writer.bytes, 0, writer.length()));
```

```output
[5, 172, 2, 0, 0, 0, 0, 0, 0, 248, 63]
-3 300 1.5 true
154862059
```

## Install

```sh
frog add byte_buffer
```

## What it gives

| Member | Does |
|---|---|
| `ByteWriter` | `u8`, `u16`, `u32`, `varUInt`, `varInt`, `f64`, `raw`, `block`; the result is its `bytes` |
| `ByteReader` | `readU8`, `readU16`, `readU32`, `readVarUInt`, `readVarInt`, `readF64`, `readRaw`, `readBlock`, `skip`; `ByteReader.slice(bytes, start, end)` reads a part of a list |
| `adler32(bytes, start, end)` | the checksum of RFC 1950 |
| `floatParts`, `floatFromParts` | a Float and the two 32-bit halves of its IEEE 754 form |

## Reading input you do not trust

A `ByteReader` never reads past its end. A read that does not fit, a length larger than what is left, or a
malformed variable-length integer sets `failed`; from then on every read returns zero or an empty list. Decode
first, check `failed` (or `finished()`) once at the end, and discard the result if it is set.

## Notes

- Froglet has no bit operators, so everything here is integer arithmetic. It runs on every host, the browser
  playground included, at the speed of the host's Froglet tier.
- The integer encodings are the ones the host's `fory` module writes: the tests compare them byte for byte.
- Strings are not covered: Froglet source cannot read a String's characters as numbers. Where the host has the
  `fory` module, `fory.encode` writes them.
