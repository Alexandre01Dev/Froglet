# PersistentList

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type PersistentList); Editors/Language/froglet-language.json (types: PersistentList, its documentation).

Immutable list value with structural sharing (32-way trie): updates return a new list.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun add(value: Any): PersistentList`: Returns a new PersistentList with value appended; this one is unchanged. @param value Value to append. Examples: `std-parallel-immutable-results`.
- `fun contains(value: Any): Bool`: Returns whether this PersistentList contains value. @param value Value to find.
- `property last: Any`: Returns the last value. Fails on an empty PersistentList. Read-only.
- `property length: Int`: Returns the number of values in this PersistentList. Read-only.
- `fun removeLast(): PersistentList`: Returns a new PersistentList without its last value. Fails on an empty PersistentList.
- `fun set(index: Int, value: Any): PersistentList`: Returns a new PersistentList with the value at index replaced; this one is unchanged. @param index Zero-based index; negative counts from the end. @param value Replacement value.

## Example

Example `std-parallel-immutable-results` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-parallel-immutable-results): Return values a worker can hand back. Its output is checked by `verify`.

```froglet
include std.parallel as parallel

fun digitsOf(n: Int): PersistentList<Int> {
    PersistentList<Int> digits = PersistentList<Int>()
    var x = n
    while (x > 0) {
        digits = digits.add(x % 10)
        x = x / 10
    }
    return digits
}

fun allDigits(numbers: List<Int>): List<PersistentList<Int>> {
    return await parallel.map(numbers, digitsOf, sequential: false)
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    print(await allDigits([123, 45, 9]))
}
check().detach()
```

Output of the driver:

```text
[PersistentList[3, 2, 1], PersistentList[5, 4], PersistentList[9]]
```
