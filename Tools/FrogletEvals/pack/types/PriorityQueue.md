# PriorityQueue

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type PriorityQueue); Editors/Language/froglet-language.json (types: PriorityQueue, its documentation).

Mutable identity-based binary min-heap: the lowest priority pops first, ties in push order.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun clear(): Void`: Removes every item from this PriorityQueue.
- `property length: Int`: Returns the number of items in this PriorityQueue. Read-only. Examples: `set-priority-queue`, `recipe-task-priority`.
- `fun peek(): Any`: Returns the item that pops next without removing it. Fails on an empty PriorityQueue.
- `fun pop(): Any`: Removes and returns the item with the lowest priority. Fails on an empty PriorityQueue. Examples: `set-priority-queue`, `recipe-task-priority`.
- `fun push(item: Any, priority: Number): Void`: Adds item with a priority. The lowest priority pops first; equal priorities pop in the order they were pushed. @param item Item to add. @param priority Ordering key; NaN is refused. Examples: `set-priority-queue`, `recipe-task-priority`.

## Example

Example `set-priority-queue` (Tools/FrogletEvals/suites/froglet-usage/tasks/set-priority-queue): Take items in priority order (priority queue). Its output is checked by `verify`.

```froglet
var jobs = PriorityQueue<String>()
jobs.push("backup", 5)
jobs.push("outage", 1)
jobs.push("email", 3)
while (jobs.length > 0) {
    print(jobs.pop())
}
```

Output:

```text
outage
email
backup
```

Other examples that name it: `recipe-task-priority`.
