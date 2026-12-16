# Declare a function with typed parameters and a return type

`fun name(param: Type): Result { ... }` with an explicit `return`; there is no expression body with `=`. A path that ends without `return` compiles, then fails when it is taken.

Output:
```text
5 0 10
```

Not: `fun clampScore(...): Int = max(low, min(score, high))` — refused with `FLET1101: Expected ';' or a line break between statements.`; not a body whose last `return score` is missing — fails at run time with `FLET2006: Function 'clampScore' expects return type 'Int', but returned 'Null'.`

Keywords: function, def, method, return type, parameters, typed function, fn, func
