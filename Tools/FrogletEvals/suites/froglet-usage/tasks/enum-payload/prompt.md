# Give enum cases values (payloads)

A case can carry values, `Rect(Float, Float)`: they are positional and unnamed, built `Shape.Rect(2.0, 3.5)` and bound in order in a pattern, whatever names the pattern uses. Two enum values are `==` when case and payloads match.

Output:
```text
circle r=1.5 rect 2x3.5
Rect(2, 3.5) true
```

Not: `Rect(width: Float, height: Float)` — refused with `FLET1103: Expected CloseParenthesisToken, found ColonToken.`; not `sealed class Shape` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `Shape.Rect(height, width) => ...` written in another order than the declaration — prints `circle r=1.5 rect 3.5x2` instead of `circle r=1.5 rect 2x3.5`

Keywords: enum payload, associated values, sealed class, tagged union, discriminated union, algebraic data type, variant
