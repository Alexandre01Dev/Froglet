# Keep objects of different classes in one list

Give the list the interface type, `List<Priced> cart = [...]`; an untyped `[Book(), Lamp()]` is a `List<Any>`. Note that `0..n` already stops before `n`.

Output:
```text
54
```

Not: `var mixed = [Book(), Lamp()]; total(mixed)` — refused with `FLET1216: Argument for parameter 'items' expects 'List<Priced>', but received 'List<Any>'.`; not `for (i in 0..items.length - 1)` — prints `42` instead of `54`

Keywords: heterogeneous list, polymorphism, list of interface, List<Any>, collection of objects, range
