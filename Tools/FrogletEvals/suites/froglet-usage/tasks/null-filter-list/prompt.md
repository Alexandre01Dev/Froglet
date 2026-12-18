# Remove the nulls from a list

Test each element with `!= null`, which also narrows it for `add`; a truthiness test is refused there (`FLET1226`) and would drop "" too.

Output:
```text
[a, , b] 3
```

Not: `raw.filter(s -> s)` — prints `[a, b] 2` instead.

Keywords: filterNotNull, remove nulls, compact, filter None, non-null, skip null, nullable elements
