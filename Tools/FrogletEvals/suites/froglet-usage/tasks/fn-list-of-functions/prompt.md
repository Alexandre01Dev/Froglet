# Keep functions in a list and run them in order

A list of functions is typed `List<fun(Int): Int>`; each one is called like any function. Feed each step the running value, not the starting one.

Output:
```text
27
```

Not: an untyped list mixing `fun(x: Int)` and `fun(x: Int, y: Int)` — refused with `FLET1216: Argument for parameter 'steps' expects 'List<fun(Int): Int>', but received 'List<Any>'.`; not `value = step(start)` — prints `-1` instead of `27`

Keywords: list of functions, pipeline, middleware, chain, steps, callbacks list, fold
