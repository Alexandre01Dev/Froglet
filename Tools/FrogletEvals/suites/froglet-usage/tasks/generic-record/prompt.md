# Declare a generic record

A record takes type parameters, `record Pair<A, B>`, inferred when it is built; generic functions take and return it like any type.

Output:
```text
Pair(frog, 3) Pair(3, frog)
Int String
```

Not: `data class Pair<A, B>(val first: A, val second: B)` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `swap` returning `Pair(first: p.first, second: p.second)` — refused with `FLET1217: Function 'swap' returns 'Pair<B, A>', but this expression is 'Pair<A, B>'.`; not the same body with the return type changed to `Pair<A, B>` to make it compile — prints `Pair(frog, 3) Pair(frog, 3)` instead of `Pair(frog, 3) Pair(3, frog)`

Keywords: generic record, Pair, tuple, generic data class, type parameters, Pair<A, B>
