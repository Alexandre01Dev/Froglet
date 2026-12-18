# Sort a copy without changing the original

`sort()` changes the list it is called on, and assigning a list shares it: copy with `xs[:]` (or `xs.clone()`) first.

Output:
```text
[42, 7, 19] [7, 19, 42]
```

Not: `var ranked = scores` — prints `[7, 19, 42] [7, 19, 42]` instead.

Keywords: sorted copy, sorted(), toSorted, copy then sort, keep original, immutable sort
