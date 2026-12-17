# PersistentMap

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type PersistentMap); Editors/Language/froglet-language.json (types: PersistentMap, its documentation).

Immutable map value with structural sharing (CHAMP trie): updates return a new map; iterates in hash order.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun containsKey(key: Any): Bool`: Returns whether this PersistentMap contains key. @param key Key to find.
- `fun get(key: Any, fallback?: Any): Any`: Returns the value for key, an optional fallback, or null. @param key Key to read. @param fallback Value used when missing.
- `property length: Int`: Returns the number of entries in this PersistentMap. Read-only.
- `fun remove(key: Any): PersistentMap`: Returns a new PersistentMap without key; this one is unchanged. @param key Key to remove.
- `fun set(key: Any, value: Any): PersistentMap`: Returns a new PersistentMap with key bound to value; this one is unchanged. @param key Key to store. @param value Value to store.

No verified example names this type.
