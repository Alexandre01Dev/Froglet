# Any

Sources: Editors/Language/froglet-language.json (types: Any, its documentation).

Dynamic value; compatibility is deferred to runtime operations.

No source lists its members.

## Example

Example `null-safe-cast` (Tools/FrogletEvals/suites/froglet-usage/tasks/null-safe-cast): Cast a value only when it has the right type. Its output is checked by `verify`.

```froglet
List<Any> values = ["frog", 3, "toad"]
for (v in values) {
    String? text = v as? String
    print(text?.toUpper() ?? "(not text)")
}
```

Output:

```text
FROG
(not text)
TOAD
```

Other examples that name it: `async-pool-for`, `iface-with-base-class`, `iface-extends`, `async-declare`, `std-store-fields`, `iface-type-test`, `iface-implement`, `iface-several` and 6 more.
