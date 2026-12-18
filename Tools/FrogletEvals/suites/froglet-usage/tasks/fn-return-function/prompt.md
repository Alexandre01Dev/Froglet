# Return a function from a function

The return type is a function type, `fun(Int): Int`, and the returned lambda keeps `n`. It needs typed parameters: an untyped `x -> x + n` fails at run time against that return type.

Output:
```text
7 11
```

Not: `fun adder(n: Int): (Int) -> Int` — refused with `FLET1103: Expected IdentifierToken, found OpenParenthesisToken.`; not `return x -> x + n` — fails at run time with `FLET2006: Function 'adder' expects return type 'fun(Int): Int', but returned 'Function'.`

Keywords: return function, function factory, currying, closure, partial application, higher-order
