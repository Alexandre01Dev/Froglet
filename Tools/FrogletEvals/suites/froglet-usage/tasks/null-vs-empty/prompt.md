# Tell an absent value from an empty string

Compare with `null` and check `length` separately: in a condition `""`, 0 and an empty list are false like null, so a truthiness test merges them.

Output:
```text
no note
empty note
hi
```

Not: `if (!note) { return "no note" }` — prints `no note` / `no note` / `hi` instead.

Keywords: null vs empty, isNullOrEmpty, empty string, falsy, truthiness, blank, None vs empty
