# Count the digits of a number with a base-10 logarithm

`math.log10(x)` is the base-10 logarithm and is exact on powers of ten: `log10(1000.0)` is 3.0. Dividing two natural logarithms is not exact, and truncating the result then loses a digit.

Signatures:
```froglet
module std.math
export fun log10(x: Float): Float
```

Output:
```text
1 4 3 6 1
```

Not: `Int(math.log(Float(n)) / math.log(10.0)) + 1` — prints `1 3 3 6 1` instead of `1 4 3 6 1`.

Keywords: log10, logarithm base 10, Math.log10, digit count, number of digits, std.math
