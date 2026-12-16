# Extend a class and implement an interface at the same time

The base class comes first with `extends`, then the interfaces after a colon: `class Toad extends Animal : Named`.

Output:
```text
toad 4 true true
```

Not: `class Toad extends Animal implements Named` — refused with `FLET1103: Expected OpenBraceToken, found IdentifierToken.`; not `class Toad : Animal(), Named` — refused with `FLET1103: Expected OpenBraceToken, found OpenParenthesisToken.`

Keywords: extends and implements, base class plus interface, class Foo : Bar(), Baz, inheritance
