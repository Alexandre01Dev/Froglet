# Take a function as a parameter

A function type is written `fun(Int): Int`. The lambda passed to it must declare its parameter types: the short `n -> n + 5` compiles, then fails when it reaches a typed parameter.

Output:
```text
11 18
```

Not: `fun twice(f: (Int) -> Int, x: Int)` — refused with `FLET1103: Expected IdentifierToken, found OpenParenthesisToken.`; not `twice(n -> n + 5, x)` — fails at run time with `FLET2005: Parameter 'f' expects 'fun(Int): Int', but received 'Function'.`

Keywords: function type, callback, higher-order function, Func, Function<T, R>, (Int) -> Int, lambda parameter
