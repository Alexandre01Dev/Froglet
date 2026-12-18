# Print a value that may be null

`print(nickname)` with a `String?` is refused (`FLET1216: Argument for native parameter 'values' expects 'Any', but received 'String?'.`); interpolate it (null prints `null`) or give a fallback with `??`. JavaScript's `||` compiles but gives a Bool.

Output:
```text
null
(none)
```

Not: `print(nickname || "(none)")` — prints `true` where the example prints `(none)`.

Keywords: print null, nullable, optional, None, ??, default, String?, null safety
