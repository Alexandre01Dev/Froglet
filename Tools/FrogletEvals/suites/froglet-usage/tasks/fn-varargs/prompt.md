# Accept any number of arguments

There are no variadic parameters: take a `List` and let the caller write `[...]`.

Output:
```text
6 0
```

Not: `fun sumAll(values: Int...)` — refused with `FLET1103: Expected CloseParenthesisToken, found DotDotToken.`; not `fun sumAll(vararg values: Int)` — refused with `FLET1103: Expected CloseParenthesisToken, found IdentifierToken.`; not `var total = values[0]` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: varargs, variadic, *args, params, rest parameter, vararg, spread
