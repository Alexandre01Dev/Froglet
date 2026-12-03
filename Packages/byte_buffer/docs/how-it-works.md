# How it works, and why

The encodings `byte_buffer` writes, byte by byte, how it computes them without bit operators, and the choices
behind them.

## The encodings

| Method | Bytes | Layout |
|---|---|---|
| `u8` | 1 | the value |
| `u16` | 2 | little-endian |
| `u32` | 4 | little-endian |
| `varUInt` | 1–9 | seven bits per byte, least significant group first; the high bit set means another byte follows; a ninth byte, when reached, carries eight bits |
| `varInt` | 1–9 | ZigZag, then the same: 0, -1, 1, -2, 2… become 0, 1, 2, 3, 4… so small values of either sign are short |
| `f64` | 8 | the IEEE 754 binary64 bits, little-endian |
| `raw` | n | the bytes |
| `block` | 1–9 + n | the length as a `varUInt`, then the bytes |

`varUInt` and `varInt` are the VAR_UINT64 and VARINT64 encodings of the Apache Fory XLang specification, and
`f64` its FLOAT64, so bytes written here are what the host's `fory` module writes for the same values. The tests
compare the two byte for byte on 29 edge values and on floats down to the smallest subnormal.

```froglet run
import byte_buffer.{ByteWriter};

for (value in [0, 1, -1, 63, 64, 300, -300, 1764763200000]) {
    var writer = ByteWriter();
    writer.varInt(value);
    print(value, writer.bytes);
}
```

```output
0 [0]
1 [2]
-1 [1]
63 [126]
64 [128, 1]
300 [216, 4]
-300 [215, 4]
1764763200000 [128, 168, 171, 193, 220, 102]
```

## Without bit operators

Froglet has `+ - * / %` on integers and no shifts or masks. Everything is done with division and remainder:
`value % 128` is the low seven bits, `value / 128` the shift.

- **ZigZag** is usually `(n << 1) ^ (n >> 63)`. Here: for `n >= 0` the result is `2n`; for `n < 0` it is
  `2(-(n + 1)) + 1`. Forming `2n` would overflow for large values, so the first byte is built from the low six
  bits of the magnitude and the sign, and the rest of the magnitude follows as groups of seven. Every `Int`
  round-trips, the smallest one included.
- **Floats**: the sign is read by comparison (and `-0.0` by its display, the one way Froglet shows it); the
  exponent is found by multiplying or dividing by powers of two until the value is in [1, 2), which is exact in
  binary floating point; the 52-bit mantissa is the remainder times 2^52. Subnormals, infinities and NaN have
  their own branches. Decoding rebuilds the value with the same exact multiplications.
- **Adler-32** (RFC 1950) is two sums modulo 65521. The sums are reduced once every 5552 bytes rather than
  after each byte, which is what makes it one addition per byte on the virtual machine.

## Reading fails closed

A `ByteReader` holds the list, a position and an end. Every read first checks that what it needs lies before
the end; if not, it sets `failed` and returns zero or an empty list, and so does every read after it. A length
prefix (`readBlock`, `readRaw`) is compared with the bytes left **before** anything is copied, so a length taken
from damaged input cannot make the reader allocate or loop for more than the input holds. A variable-length
integer that is cut short, or whose ninth byte does not fit an `Int`, fails the same way. `finished()` is true
only when every byte was consumed and nothing failed: the test a decoder ends with.

The error is a flag rather than a `Result` or an exception so that a decoder reads a whole structure in a
straight line and checks once, and so that the code compiles on Froglet's native C backend, which does not carry
`Result` values yet.

## Decisions

- **Fory's integer encodings rather than an invention**: they are documented, other languages read them, and
  the host module can check this package's bytes.
- **Adler-32 rather than CRC-32**: CRC needs exclusive-or, which Froglet source can only emulate bit by bit.
- **No strings**: Froglet source cannot read a String's characters as numbers, so it cannot produce UTF-8. That
  needs the host (`fory.encode` writes strings).
- **A byte is typed `UInt8` before it is appended**, and the reader's methods are named `readU8`, `readVarInt`…
  rather than mirroring the writer's names: both are what the native C backend accepts today.

## Limits and guarantees

- A writer never fails; a value out of range for its width (`u8(300)`) is a Froglet runtime error at the call.
- A reader never reads outside `[at, end)` and never throws on malformed input.
- Speed on the virtual machine: about 4 MB/s for Adler-32; 200 000 `varInt` + `u32` writes and reads in under
  3 s. Natively, the same code is compiled C.
