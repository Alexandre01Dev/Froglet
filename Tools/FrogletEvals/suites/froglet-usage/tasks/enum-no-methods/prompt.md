# Add a method to an enum

Enums hold no methods or fields: write a top-level function that matches on the enum. A lookup map instead loses the compiler's check that every case is handled.

Output:
```text
South West East
```

Not: `fun turn(): Dir { ... }` inside the enum — refused with `FLET1103: Expected IdentifierToken, found FunKeyword.`; not a `Map<Dir, Dir>` lookup that misses a case — fails at run time with `FLET2502: Map does not contain key 'West'.`

Keywords: enum method, enum function, extension, enum with fields, behaviour on enum, switch
