# Return "nothing found" from a generic function

Return `T?` and `null` when nothing matches. `print` refuses a nullable argument, so show it through interpolation or `??`.

Output:
```text
8 null none
```

Not: `Int? n = ...; print(n)` — refused with `FLET1216: Argument for native parameter 'values' expects 'Any', but received 'Int?'.`; not a loop that keeps going and returns the last match — prints `6 null none` instead of `8 null none`

Keywords: Optional, nullable return, find, firstOrNull, Option<T>, Maybe, null result
