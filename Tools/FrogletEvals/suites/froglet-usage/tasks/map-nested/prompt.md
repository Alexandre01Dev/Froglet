# Add a value to a nested map

Create the inner map before writing into it: `scores["mo"]["math"] = 4` reads `scores["mo"]` first, which fails with `FLET2502` when it is missing. The empty inner map must be a typed local, since `scores["mo"] = {}` is refused (`FLET1215`).

Output:
```text
{kat: {math: 7}, mo: {math: 4}}
```

Not: `scores["mo"]["math"] = 4` before `scores["mo"]` exists — fails at run time with `FLET2502: Map does not contain key 'mo'.`

Keywords: nested map, map of maps, getOrPut, setdefault, computeIfAbsent, inner map, autovivification, 2D dict
