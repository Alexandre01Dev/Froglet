# Add a second, named constructor

`init name(...)` declares a named constructor, called `Type.name(...)`; it sets the fields itself. Calling `Temperature(...)` inside it builds a second object and throws it away.

Output:
```text
21.5 100
```

Not: `companion object { fun fromFahrenheit(...) }` — refused with `FLET1106: A class body can contain only fields, a constructor, and methods.`; not `Temperature((fahrenheit - 32.0) * 5.0 / 9.0)` inside the named `init` — prints `21.5 0` instead of `21.5 100`

Keywords: named constructor, factory method, secondary constructor, static factory, classmethod, alternate constructor
