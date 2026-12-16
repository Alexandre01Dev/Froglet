# Print an enum value with its type name

An enum value prints as its variant name (`Waiting`, or `Done(frog.zip)` with a payload), without the type; `typeOf(value)` gives the type name.

Output:
```text
Status.Waiting Done(frog.zip)
```

Not: `print(a, b)` — prints `Waiting Done(frog.zip)` where the example prints `Status.Waiting Done(frog.zip)`.

Keywords: print enum, enum name, toString, name(), variant, typeOf, Status.Waiting
