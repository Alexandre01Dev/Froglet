# Make a field read-only after construction

`readonly` fields are written only by the class's own code, normally its `init`; `val` does not exist. A `readonly Int` that `init` forgets is not an error: it stays 0.

Output:
```text
42 paid
```

Not: `Order(1).id = 2` — refused with `FLET1412: Readonly field 'id' can be written only inside class 'Order'.`; not `val id: Int` — refused with `FLET1106: A class body can contain only fields, a constructor, and methods.`; not an `init` that never assigns `this.id` — prints `0 paid` instead of `42 paid`

Keywords: readonly, val, final, immutable field, const member, set once, let
