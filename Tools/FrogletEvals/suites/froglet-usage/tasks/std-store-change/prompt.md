# Migrate a store field when a reload changes its type

A migration hook receives a `store.Change`: `typeOf(name)` and `value(name)` read the old version, `set(name, value)` writes the new one, and `accept(name)` lets a conflict go through the policy. The old value is `Any?`: cast it with `as` before computing.

Signatures:
```froglet
module std.store
export class Change {
    fun had(name: String): Bool
    fun value(name: String): Any?
    fun typeOf(name: String): String
    fun set(name: String, value: Any?)
    fun accept(name: String)
}
```

Output:
```text
[hearts=6] [] true false
```

Not: `change.set("hearts", lives * 2) without change.accept("lives")` — prints `[hearts=6] [lives] true false` instead of `[hearts=6] [] true false`.

Keywords: store var, hot reload, migration, schema migration, onReload, Change, state transfer, std.store
