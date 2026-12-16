# Pick a function by name from a map (dispatch table)

A map can hold functions, `Map<String, fun(Int, Int): Int>`. Look the name up with `get`, which gives null for an unknown name; `operations[op]` fails at run time instead.

Output:
```text
5 20 unknown pow
```

Not: `var f = operations[op]` — fails at run time with `FLET2502: Map does not contain key 'pow'.`

Keywords: dispatch table, command map, strategy, function map, lookup table, switch on string
