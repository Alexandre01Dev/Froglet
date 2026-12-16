# Use a default value when a value is null

`a ?? b` gives `b` only when `a` is null (0, false and "" are kept); there is no `?:` (it does not parse), and `||` is a Boolean or that answers `true`.

Output:
```text
guest
0
```

Not: `input || "guest"` — prints `true` / `true` instead.

Keywords: default, ??, elvis, ?:, null coalescing, or else, getOrDefault, orElse, ||
