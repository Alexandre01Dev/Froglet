# Write a lambda (anonymous function)

`fun(x: Int): Int { ... }`, `fun(x: Int): Int => expr` and `(x: Int) => expr` are lambdas you can store; the short `v -> expr` fits the standard library's `map` and `filter`. Kotlin's `{ x -> ... }` is a block, not a lambda.

Output:
```text
16 8 4 [25, 49]
```

Not: `var cube = { x: Int -> x * x * x }` — refused with `FLET1202: Undefined name 'x'.`; not `(x: Int): Int => x / 2` — refused with `FLET1103: Expected CloseParenthesisToken, found ColonToken.`; not `fun(Int): Int cube = x -> x * x * x` — fails at run time with `FLET2005: Expected a value of type 'fun(Int): Int', found 'Function'.`

Keywords: lambda, anonymous function, arrow function, closure, => , ->, function literal
