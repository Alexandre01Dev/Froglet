# SortedMap

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type SortedMap); Editors/Language/froglet-language.json (types: SortedMap, its documentation).

Mutable identity-based map ordered by key (B+tree): floor, ceiling and range queries; numbers or Strings.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun ceiling(key: Any): Any`: Returns the smallest key not below key, or null. @param key Lower bound, inclusive.
- `fun clear(): Void`: Removes every entry from this SortedMap.
- `fun containsKey(key: Any): Bool`: Returns whether this SortedMap contains key. @param key Key to find.
- `property first: Any`: Returns the smallest key. Fails on an empty SortedMap. Read-only. Examples: `set-sorted-map`.
- `fun floor(key: Any): Any`: Returns the largest key not above key, or null. @param key Upper bound, inclusive.
- `fun get(key: Any, fallback?: Any): Any`: Returns the value for key, an optional fallback, or null. @param key Key to read. @param fallback Value used when missing.
- `property last: Any`: Returns the largest key. Fails on an empty SortedMap. Read-only. Examples: `set-sorted-map`.
- `property length: Int`: Returns the number of entries in this SortedMap. Read-only.
- `fun range(from: Any, to: Any): PersistentList`: Returns the keys from from, inclusive, to to, exclusive, in order. @param from Lower bound, inclusive. @param to Upper bound, exclusive.
- `fun remove(key: Any): Bool`: Removes key and returns whether it existed. @param key Key to remove.
- `fun set(key: Any, value: Any): Any`: Stores a value for key, in key order, and returns the value. Keys are all numbers or all Strings. @param key Key to store. @param value Value to store.

## Example

Example `set-sorted-map` (Tools/FrogletEvals/suites/froglet-usage/tasks/set-sorted-map): Keep a map sorted by key. Its output is checked by `verify`.

```froglet
var stock = SortedMap<String, Int>()
stock["pear"] = 3
stock["apple"] = 5
stock["fig"] = 1
for (fruit, count in stock) {
    print(fruit, count)
}
print(stock.first, stock.last)
```

Output:

```text
apple 5
fig 1
pear 3
apple pear
```
