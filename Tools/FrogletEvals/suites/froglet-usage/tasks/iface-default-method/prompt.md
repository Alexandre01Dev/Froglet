# Share a method body between implementations (no default methods)

An interface method cannot have a body. Put the shared body in an `abstract class` that implements the interface and extend it; a subclass that overrides it must keep the same parameters.

Output:
```text
hello from frog
ribbit
```

Not: `fun greet(): String { ... }` inside the interface — refused with `FLET1416: Interface method 'Greeter.greet' cannot declare a body.`; not `fun greet(loud: Bool)` in `Toad`, meant as the override — prints `hello from toad` instead of `ribbit`

Keywords: default method, interface body, abstract base class, mixin, trait default, shared implementation
