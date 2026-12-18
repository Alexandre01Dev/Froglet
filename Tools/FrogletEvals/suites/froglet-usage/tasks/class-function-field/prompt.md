# Store a function in a field and call it

A field can hold a function, typed `fun(String): String`, and `this.onClick(x)` calls it. A lambda stored there needs its parameter types: the short `text -> ...` form fails when it is assigned.

Output:
```text
clicked OK
sent OK
```

Not: `var onClick: (String) -> String` — refused with `FLET1103: Expected IdentifierToken, found OpenParenthesisToken.`; not `this.onClick = text -> "clicked ${text}"` — fails at run time with `FLET2403: Field 'onClick' expects 'fun(String): String', but received 'Function'.`

Keywords: callback, function field, delegate, closure, event handler, Func, lambda property
