# Declare an interface and implement it in a class

An interface lists method signatures, and `class Square : Shape` implements it. Types are nominal: a class with the right methods that does not write `: Shape` is not a `Shape`.

Output:
```text
9 true
a shape of area 9
```

Not: `class Square implements Shape` — refused with `FLET1103: Expected OpenBraceToken, found IdentifierToken.`; not `class Square` with an `area()` method but no `: Shape` — prints `9 false` instead of `9 true`

Keywords: interface, implements, protocol, trait, abstract methods, nominal typing, duck typing
