# Parse an integer from a string

`Int("42")` is refused with `FLET1216: Argument for native parameter 'value' expects 'Number', but received 'String'.`: `Int` converts numbers only, and the standard library has no `parseInt`. Read the digits yourself: each one is its position in `"0123456789"`.

Output:
```text
35
```

Not: `Int(text)` — fails when it runs: `FLET3002: Int expects a number, but received 'String'.`

Keywords: parseInt, toInt, int(), Integer.parseInt, atoi, string to int, Int.parse, convert
