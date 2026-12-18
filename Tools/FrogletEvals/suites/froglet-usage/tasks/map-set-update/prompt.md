# Replace the value of an existing key

`map[key] = value` replaces the value and keeps the key in its place; removing and setting it again moves the key to the end of the iteration order.

Output:
```text
{kat: 10, mo: 5, ada: 1}
```

Not: `scores.remove("kat")` then `scores["kat"] = 10` — prints `{mo: 5, kat: 10, ada: 1}` instead.

Keywords: update, replace, set, put, assign, overwrite, change value, insertion order
