# Call the parent's version of an overridden method

`super.greet(name)` runs the base class's method on the same object, so it sees this object's fields. Python's `super().greet(...)` is refused.

Output:
```text
HEY, KAT!
```

Not: `super().greet(name)` — refused with `FLET1446: 'super(...)' can only be the first statement of a constructor.`; not `Greeter().greet(name)` — prints `HELLO, KAT!` instead of `HEY, KAT!`

Keywords: super, base method, parent method, super(), call overridden method, extend behaviour
