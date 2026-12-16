# Declare a record (an immutable data type)

A `record` lists typed fields separated by commas, is built with every field named, prints as `Book(Dune, 412)` and compares by value. It is Froglet's data class.

Output:
```text
Book(Dune, 412) Dune true
```

Not: `Book("Dune", 412)` — refused with `FLET1276: Record 'Book' construction requires named values for every field.`; not `data class Book(val title: String, val pages: Int)` — refused with `FLET1101: Expected ';' or a line break between statements.`; not a plain `class Book` with an `init` — prints `<Book #1> Dune true` instead of `Book(Dune, 412) Dune true`

Keywords: record, data class, struct, dataclass, value object, immutable type, POJO, named fields
