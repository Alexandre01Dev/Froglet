# Deque

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Deque); Editors/Language/froglet-language.json (types: Deque, its documentation).

Mutable identity-based double-ended queue over a ring buffer; also the queue type.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `property back: Any`: Returns the back value without removing it. Fails on an empty Deque. Read-only.
- `fun clear(): Void`: Removes every value from this Deque.
- `property front: Any`: Returns the front value without removing it. Fails on an empty Deque. Read-only.
- `property length: Int`: Returns the number of values in this Deque. Read-only. Examples: `set-deque-queue`, `set-deque-window`.
- `fun popBack(): Any`: Removes and returns the back value. Fails on an empty Deque.
- `fun popFront(): Any`: Removes and returns the front value. Fails on an empty Deque. Examples: `set-deque-queue`, `set-deque-window`.
- `fun pushBack(value: Any): Void`: Appends a value at the back; with popFront, the Deque is a queue. @param value Value to append. Examples: `set-deque-queue`, `set-deque-window`.
- `fun pushFront(value: Any): Void`: Inserts a value at the front. @param value Value to insert.

## Example

Example `set-deque-queue` (Tools/FrogletEvals/suites/froglet-usage/tasks/set-deque-queue): Use a first-in, first-out queue. Its output is checked by `verify`.

```froglet
var queue = Deque<String>()
queue.pushBack("Kat")
queue.pushBack("Mo")
queue.pushBack("Ada")
while (queue.length > 0) {
    print(queue.popFront())
}
```

Output:

```text
Kat
Mo
Ada
```

Other examples that name it: `set-deque-window`, `recipe-queue-simulation`.
