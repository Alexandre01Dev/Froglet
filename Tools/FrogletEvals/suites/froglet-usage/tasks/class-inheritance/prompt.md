# Extend a base class and call its constructor

Every class can be extended (there is no `open`): `class Dog extends Animal`, and the subclass constructor starts with `super(...)`. Leaving out `super(...)` compiles, and the base's fields stay null.

Output:
```text
Rex collie true
```

Not: `open class Animal` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `class Dog : Animal` — refused with `FLET1424: Type 'Animal' is not an interface.`; not a `Dog` init without `super(name)` — prints `null collie true` instead of `Rex collie true`

Keywords: inheritance, extends, subclass, super, base class, open class, derived class, parent constructor
