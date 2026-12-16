# Write a generic function that takes a function

A function parameter can use the type parameter, `test: fun(T): Bool`; the caller passes a lambda with typed parameters, and `T` is inferred from the list.

Output:
```text
[2, 4]
[frog]
```

Not: `keep([1, 2], fun(s: String): Bool { ... })` — refused with `FLET1216: Argument for parameter 'test' expects 'fun(Int): Bool', but received 'fun(String): Bool'.`

Keywords: filter, higher-order function, predicate, generic lambda, Func<T, bool>, callback, Predicate
