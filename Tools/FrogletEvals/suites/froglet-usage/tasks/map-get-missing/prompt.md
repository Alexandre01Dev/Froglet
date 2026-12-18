# Read a key that may be missing

`map[key]` stops the program with `FLET2502` when the key is missing, unlike Python's `get` or JavaScript's `undefined`; `get(key, fallback)` returns the fallback instead.

Output:
```text
0
12
```

Not: `stock["kiwis"]` — fails at run time with `FLET2502: Map does not contain key 'kiwis'.`

Keywords: get, getOrDefault, getOrElse, missing key, KeyError, default value, dict.get, undefined
