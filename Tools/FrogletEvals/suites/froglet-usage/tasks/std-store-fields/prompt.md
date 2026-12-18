# Build store fields from a flat list of name, type and value

`store.fieldsOf(flat)` reads a list of name, type, value, name, type, value... into `store.Field`s, each with `name`, `type` and `value`: three entries per field, the type as written.

Signatures:
```froglet
module std.store
export class Field {
    var name: String
    var type: String
    var value: Any?
}
export fun fieldsOf(flat: List<Any?>): List<Field>
```

Output:
```text
[score: Int, name: String, speed: Float]
```

Not: `describeFields(["score", 120, "name", "Ada"]) read as name, value pairs` — the run fails with `FLET2012: Cannot cast an 'Int' to 'String'.`.

Keywords: fieldsOf, Field, store fields, reflection, serialization, state snapshot, std.store
