# std.store

Source: Bundled/std.store/project.pad. The policy and the migration hook of store var fields, the state a reload carries over. Modules: `std.store`.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Store/StandardStoreModule.cs (Froglet.StandardLibrary.Store.StandardStoreModule: the Froglet text it generates, exported declarations):

- `enum OnRemoved { drop, refuse }`: What a reload does with a store field the new code no longer declares: `drop` it (the default) or `refuse` the reload, the old version running on. Examples: `std-store-policy`.
- `enum OnRetyped { reset, refuse }`: What a reload does with a store field whose type changed in a way that loses data: `reset` it to its new initialiser (the default) or `refuse` the reload. Widening (Int to Float, T to T?) always keeps the value. Examples: `std-store-policy`.
- `class Field`: One store field: its name, its type as written, and its value.
  - `var name: String`
  - `var type: String`
  - `var value: Any?`
  - `init(name: String, type: String, value: Any?)`
- `class Change`: A reload in progress, as a migration hook sees it: the old version's fields with their values, the new version's with their initial values, and the conflicts the policy will decide. `set` writes a value into the new version; `accept` lets a conflict go through the policy's default (drop or reset). Examples: `std-store-change`.
  - `var old: List<Field>`
  - `var incoming: List<Field>`
  - `var conflicts: List<String>`
  - `var setter: fun(String, Any?): Void`
  - `var accepter: fun(String): Void`
  - `init(old: List<Field>, incoming: List<Field>, conflicts: List<String>, setter: fun(String, Any?): Void, accepter: fun(String): Void)`
  - `fun had(name: String): Bool`: Whether the old version had the field `name`.
  - `fun value(name: String): Any?`: The old value of the field `name`, null when the old version had no such field.
  - `fun typeOf(name: String): String`: The old type of the field `name`, as written, or "" when the old version had no such field.
  - `fun set(name: String, value: Any?)`: Writes `value` into the new version's field `name`: it is then neither kept, reset nor a conflict.
  - `fun accept(name: String)`: Lets the conflict on `name` (a removed field, a retyped one) go through: dropped or reset.
- `fun fieldsOf(flat: List<Any?>): List<Field>`: Fields from a flat list name, type, value, name, type, value, …: how a runner hands them over. Examples: `std-store-fields`, `std-store-change`.

Include, as the examples write it: `include std.store as store`.

## Example

Example `std-store-fields` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-store-fields): Build store fields from a flat list of name, type and value. Its output is checked by `verify`.

```froglet
include std.store as store

fun describeFields(flat: List<Any?>): List<String> {
    List<String> lines = []
    for (field in store.fieldsOf(flat)) {
        lines.add("${field.name}: ${field.type}")
    }
    return lines
}
```

driver.flet, appended after the solution by the grader:

```froglet
print(describeFields(["score", "Int", 120, "name", "String", "Ada", "speed", "Float", 2.5]))
```

Output of the driver:

```text
[score: Int, name: String, speed: Float]
```

Other examples that include it: `std-store-policy`, `std-store-change`.
