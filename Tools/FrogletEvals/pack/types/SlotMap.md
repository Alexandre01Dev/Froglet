# SlotMap

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type SlotMap); Editors/Language/froglet-language.json (types: SlotMap, its documentation).

Mutable identity-based slot map: insert returns a generational Int handle; get, set and remove by handle are O(1).

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun clear(): Void`: Removes every value; every handle given out so far becomes stale.
- `fun contains(handle: Int): Bool`: Returns whether a handle still names a live value. @param handle Handle returned by insert.
- `fun get(handle: Int): Any`: Returns the value a handle names, or null when the handle is stale. @param handle Handle returned by insert.
- `fun handleAt(index: Int): Int`: Returns the handle of the value at a position in iteration order. @param index Zero-based position.
- `fun insert(value: Any): Int`: Adds value and returns its handle, an Int that is never 0. @param value Value to add.
- `property length: Int`: Returns the number of live values in this SlotMap. Read-only.
- `fun remove(handle: Int): Bool`: Removes the value a handle names, in O(1), and returns whether it was live. @param handle Handle returned by insert.
- `fun set(handle: Int, value: Any): Bool`: Replaces the value a handle names; returns false, changing nothing, when the handle is stale. @param handle Handle returned by insert. @param value Replacement value.

No verified example names this type.
