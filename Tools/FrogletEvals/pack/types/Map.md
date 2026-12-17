# Map

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Map); Editors/Language/froglet-language.json (types: Map, its documentation).

Mutable identity-based insertion-ordered map.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun clear(): Void`: Removes every entry from this Map. Examples: `std-memory-pressure`.
- `fun containsKey(key: Any): Bool`: Returns whether this Map contains key. @param key Key to find. Examples: `map-group-by`, `map-contains-key`.
- `fun get(key: Any, fallback?: Any): Any`: Returns the value for key, an optional fallback, or null. @param key Key to read. @param fallback Value used when missing. Examples: `null-typed-safe-call`, `map-remove`.
- `property length: Int`: Returns the number of entries in this Map. Read-only. Examples: `null-typed-safe-call`, `map-group-by`.
- `fun remove(key: Any): Bool`: Removes key and returns whether it existed. @param key Key to remove. Examples: `map-remove`.
- `fun set(key: Any, value: Any): Any`: Stores a value for key and returns the value. @param key Key to store. @param value Value to store.

## Example

Example `null-typed-safe-call` (Tools/FrogletEvals/suites/froglet-usage/tasks/null-typed-safe-call): Call a method on a value read with get. Its output is checked by `verify`.

```froglet
Map<String, String> notes = {mon: "gym"}
for (day in ["mon", "tue"]) {
    String? note = notes.get(day)
    print(day, note?.length ?? -1)
}
```

Output:

```text
mon 3
tue -1
```

Other examples that name it: `map-remove`, `map-group-by`, `std-memory-pressure`, `recipe-word-frequency`, `map-create-literal`, `map-get-missing`, `map-is-empty`, `map-contains-key` and 32 more.
