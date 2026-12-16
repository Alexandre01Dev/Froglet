# Check whether a string contains another

`contains` is ordinal and case-sensitive. Testing `indexOf(...) > 0` instead misses a match at position 0.

Output:
```text
true true
false true
```

Not: `text.indexOf("The") > 0` — prints `true false` where the example prints `true true`.

Keywords: contains, includes, in, has substring, find, search, indexOf, strstr
