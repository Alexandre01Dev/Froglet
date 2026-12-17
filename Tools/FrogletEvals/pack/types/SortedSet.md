# SortedSet

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type SortedSet); Editors/Language/froglet-language.json (types: SortedSet, its documentation).

Mutable identity-based set kept in order (B+tree): floor, ceiling and range queries; numbers or Strings.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun add(value: Any): Bool`: Adds value in order and returns whether it was absent. Values are all numbers or all Strings. @param value Value to add. Examples: `set-sorted-set`.
- `fun ceiling(value: Any): Any`: Returns the smallest value not below value, or null. @param value Lower bound, inclusive. Examples: `set-sorted-set`.
- `fun clear(): Void`: Removes every value from this SortedSet.
- `fun contains(value: Any): Bool`: Returns whether this SortedSet contains value. @param value Value to find.
- `property first: Any`: Returns the smallest value. Fails on an empty SortedSet. Read-only. Examples: `set-sorted-set`.
- `fun floor(value: Any): Any`: Returns the largest value not above value, or null. @param value Upper bound, inclusive. Examples: `set-sorted-set`.
- `property last: Any`: Returns the largest value. Fails on an empty SortedSet. Read-only. Examples: `set-sorted-set`.
- `property length: Int`: Returns the number of values in this SortedSet. Read-only.
- `fun range(from: Any, to: Any): PersistentList`: Returns the values from from, inclusive, to to, exclusive, in order. @param from Lower bound, inclusive. @param to Upper bound, exclusive.
- `fun remove(value: Any): Bool`: Removes value and returns whether it was present. @param value Value to remove.

## Example

Example `set-sorted-set` (Tools/FrogletEvals/suites/froglet-usage/tasks/set-sorted-set): Keep values sorted and find the nearest one. Its output is checked by `verify`.

```froglet
var marks = SortedSet<Int>()
for (x in [50, 10, 90, 30]) {
    marks.add(x)
}
print(marks, marks.first, marks.last)
print(marks.floor(40) ?? -1, marks.ceiling(40) ?? -1, marks.floor(5) ?? -1)
```

Output:

```text
SortedSet{10, 30, 50, 90} 10 90
30 50 -1
```
