# Return several values from a function

Froglet has no tuples: return a small record and read its fields by name. A record also prints itself, which helps while debugging.

Output:
```text
2 9 Span(2, 9)
```

Not: `fun spanOf(values: List<Int>): (Int, Int)` — refused with `FLET1103: Expected IdentifierToken, found OpenParenthesisToken.`; not `return low, high` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `var low = 0` — prints `0 9 Span(0, 9)` instead of `2 9 Span(2, 9)`

Keywords: tuple, multiple return values, pair, destructuring, return two values, out parameter
