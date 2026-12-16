# Write a generic function

Type parameters follow the name, `fun firstOr<T>(...)`, and are inferred from the arguments. Indexing an empty list is a run-time error, so a function that may get one needs its own fallback.

Output:
```text
3 kat nobody
```

Not: `return items[0]` without the empty check — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: generics, type parameter, template, <T>, generic method, parametric polymorphism
