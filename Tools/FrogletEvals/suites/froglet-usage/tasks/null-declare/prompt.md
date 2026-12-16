# Declare a variable that may be absent

Write the `?` in the type, `String?`: the checker then makes every use handle null. An untyped `var` holding a function's `String?` result is not tracked, and its misuse fails only when it runs.

Output:
```text
0
```

Not: `var found = find(2)` then `found.length` — fails at run time with `FLET3004: Type 'Null' has no property 'length'.`

Keywords: nullable, optional, null, T?, String?, None, undefined, maybe, absent
