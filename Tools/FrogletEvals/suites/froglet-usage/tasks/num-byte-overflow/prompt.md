# Add to a Byte (UInt8) past 255

Arithmetic on a `Byte` gives an ordinary `Int`, and storing a value out of range back into a `Byte` fails when it runs: it never wraps to 0 (or to -128 as Java's signed byte). Wrap with `% 256` yourself.

Output:
```text
256 0
```

Not: `level = level + 1` — fails when it runs: `FLET2005: Expected a value of type 'Byte', found 'Int'.`

Keywords: byte, UInt8, overflow, wrap, 255, unsigned, exact width, Int8, toByte
