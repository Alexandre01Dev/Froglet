# Return null when a function has no result

Return `T?` and test the result with `!= null`: a truthiness test (`if (at)`) also rejects a found index of 0.

Output:
```text
negative at 0
true
```

Not: `if (at)` — prints `none` / `true` instead.

Keywords: return null, nullable return, not found, sentinel, -1, Optional return, None, find index
