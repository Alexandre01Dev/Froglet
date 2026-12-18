# Pass arguments by name

`move(x, y, dy: 1)` names an argument with a colon, skipping the defaults before it; named arguments may come in any order but never before a positional one. Passing `1` positionally fills `dx` instead.

Output:
```text
(1, 2) (6, 2) (1, 3) (0, 3)
```

Not: `move(x, y, dy = 1)` — refused with `FLET1202: Undefined name 'dy'.`; not `move(dy: 1, x, y)` — refused with `FLET1292: A positional argument cannot follow a named argument.`; not `move(x, y, 1)` — prints `(1, 2) (6, 2) (2, 2) (0, 3)` instead of `(1, 2) (6, 2) (1, 3) (0, 3)`

Keywords: named arguments, keyword arguments, kwargs, labelled arguments, argument labels, skip defaults
