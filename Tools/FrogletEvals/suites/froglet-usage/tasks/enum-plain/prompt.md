# Declare a simple enum

`enum Weekday { Mon, Tue, ... }` declares the cases, written `Weekday.Sat`, and they print as their name. An enum value never equals a string, and comparing one with `"Sat"` compiles but is always false.

Output:
```text
Mon true false
```

Not: `enum class Weekday` — refused with `FLET1103: Expected IdentifierToken, found ClassKeyword.`; not `var today = .Sat` — refused with `FLET1253: Contextual enum member '.Sat' requires a known expected enum type.`; not `day == "Sat"` — prints `Mon false false` instead of `Mon true false`

Keywords: enum, enum class, enumeration, constants, cases, string enum, union type
