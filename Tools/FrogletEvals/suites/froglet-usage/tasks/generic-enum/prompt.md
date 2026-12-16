# Declare a generic enum

An enum takes type parameters too, `enum Maybe<T>`; a case without a payload needs the type from the context, such as a typed variable.

Output:
```text
4 0 Some(4)
```

Not: `Option<Int> o = Some(4)` — refused with `FLET1214: Unknown type 'Option'.`

Keywords: generic enum, Option<T>, Maybe, sealed class, generic union, type parameter
