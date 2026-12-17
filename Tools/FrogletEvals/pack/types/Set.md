# Set

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Set); Editors/Language/froglet-language.json (types: Set, its documentation).

Mutable identity-based insertion-ordered hash set; members compare as Map keys do.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun add(value: Any): Bool`: Adds value and returns whether it was absent. A present value is left in place. @param value Value to add. Examples: `set-create-add`, `set-union-intersection`.
- `fun clear(): Void`: Removes every value from this Set.
- `fun contains(value: Any): Bool`: Returns whether this Set contains value. @param value Value to find. Examples: `set-union-intersection`, `set-difference`.
- `property length: Int`: Returns the number of values in this Set. Read-only. Examples: `set-create-add`.
- `fun remove(value: Any): Bool`: Removes value and returns whether it was present. @param value Value to remove.

## Example

Example `set-create-add` (Tools/FrogletEvals/suites/froglet-usage/tasks/set-create-add): Create a set and add values to it. Its output is checked by `verify`.

```froglet
Set<String> seen = Set()
print(seen.add("home"), seen.add("park"), seen.add("home"))
print(seen, seen.length)
```

Output:

```text
true true false
Set{home, park} 2
```

Other examples that name it: `set-union-intersection`, `set-difference`, `enum-collections`.
