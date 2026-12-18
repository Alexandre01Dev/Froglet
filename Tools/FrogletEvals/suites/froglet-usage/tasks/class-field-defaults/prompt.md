# Give class fields default values

A field default follows the type and must be a literal or an empty `[]` or `{}`; every object gets its own fresh list and map. A `var` declared inside `init` is a local variable, not the field.

Output:
```text
5 false untitled [new] {}
[]
```

Not: `var tags: List<String> = List<String>()` — refused with `FLET1405: Class field defaults must be literals or empty collection expressions.`; not `volume: Int = 5` — refused with `FLET1106: A class body can contain only fields, a constructor, and methods.`; not `init() { var volume = 5 }` — prints `0 false untitled [new] {}` instead of `5 false untitled [new] {}`

Keywords: field default, initializer, property, attribute, default value, empty list, member variable
