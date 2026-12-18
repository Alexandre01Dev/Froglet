# Use a default when a string is null

`??` gives the fallback when the left side is null (Kotlin's `?:` is refused with `FLET1103: Expected CloseParenthesisToken, found ColonToken.`). JavaScript's `||` compiles but gives a Bool.

Output:
```text
Hello, anonymous
```

Not: `nickname || "anonymous"` — prints `Hello, true` where the example prints `Hello, anonymous`.

Keywords: default value, ??, elvis, ?:, null coalescing, or else, getOrDefault, fallback
