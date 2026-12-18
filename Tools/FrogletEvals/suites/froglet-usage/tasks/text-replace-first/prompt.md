# Replace only the first occurrence

`replace` changes every occurrence (unlike JavaScript's `replace` with a string pattern); for the first one only, cut around `indexOf`.

Output:
```text
one frog, two fish
```

Not: `text.replace(old, replacement)` — prints `one frog, two frog` where the example prints `one frog, two fish`.

Keywords: replaceFirst, replace once, first occurrence, replace(…, 1), sub count, indexOf
