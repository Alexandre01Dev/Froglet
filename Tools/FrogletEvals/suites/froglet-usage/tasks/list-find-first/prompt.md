# Find the first element that matches a condition

`find(p)` answers the first matching element or null, so give a fallback with `??`. Indexing the result of `filter` fails when nothing matches.

Output:
```text
8
-1
```

Not: `scores.filter(s -> s > 50)[0]` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: find, first, firstOrNull, find(), next(), search, first matching, FirstOrDefault
