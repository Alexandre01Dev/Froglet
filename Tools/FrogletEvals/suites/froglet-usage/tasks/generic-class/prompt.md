# Write a generic container (no generic classes yet)

Classes and methods cannot take type parameters yet. A generic record holding a list, with generic top-level functions, does the job: the record is immutable but its list is not.

Output:
```text
2 Box([frog, toad])
```

Not: `class Box<T>` — refused with `FLET1103: Expected OpenBraceToken, found LessToken.`; not `fun put<T>(item: T)` inside a class — refused with `FLET1277: Method 'Shelf.put' cannot declare type parameters; only module-level functions, records and enums are generic.`; not `box = box with { items: [item] }` — prints `0 Box([])` instead of `2 Box([frog, toad])`

Keywords: generic class, Box<T>, Stack<T>, container, collection class, type parameter on class
