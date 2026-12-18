# List

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type List); Editors/Language/froglet-language.json (types: List, its documentation).

Mutable identity-based ordered collection.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `fun add(value: Any): Void`: Appends a value to this List. @param value Value to append. Examples: `list-stack-pop`, `text-reverse`.
- `fun clear(): Void`: Removes every value from this List.
- `fun contains(value: Any): Bool`: Returns whether this List contains value. @param value Value to find.
- `fun indexOf(value: Any): Int`: Returns the first matching index or -1. @param value Value to find. Examples: `text-split`, `recipe-word-frequency`.
- `fun join(separator?: String): String`: Returns the Strings of this List end to end, with separator between each two. Builds the result once, so it is how a String is assembled from many pieces. @param separator Put between each two values; "" when omitted. Examples: `text-reverse`, `text-pad-left`.
- `property last: Any`: Returns the last value without removing it. Fails on an empty List. Read-only. Examples: `list-stack-pop`.
- `property length: Int`: Returns the number of values in this List. Read-only. Examples: `list-stack-pop`, `text-reverse`.
- `fun pop(): Any`: Removes and returns the last value, so a List works as a stack. Fails on an empty List. Examples: `list-stack-pop`, `recipe-task-priority`.
- `fun removeAt(index: Int): Any`: Removes and returns the value at index. @param index Zero-based index to remove.
- `fun resize(length: Int, fill: Any): Void`: Makes this List length values long: appends fill until it is, or removes the values past it. @param length The new length, 0 or more. @param fill The value appended while the List is shorter. Examples: `text-pad-left`, `list-grid-create`.
- `fun sort(compare?: Any): Void`: Sorts this List in place, ascending and stable: numbers or Strings in their natural order, or by a comparator that answers negative, zero or positive. @param compare A fun(a, b): Int, negative when a goes first, positive when b does, zero for a tie. Examples: `text-sort-by-length`, `recipe-statistics`.
- `fun truncate(length: Int): Void`: Removes the values from position length on; a List no longer than length is left as it is. @param length The length to keep, 0 or more.

## Example

Example `list-stack-pop` (Tools/FrogletEvals/suites/froglet-usage/tasks/list-stack-pop): Use a list as a stack (push, peek, pop). Its output is checked by `verify`.

```froglet
List<String> undo = ["type", "paste"]
undo.add("delete")
print(undo.last)
while (undo.length > 0) {
    print(undo.pop())
}
```

Output:

```text
delete
delete
paste
type
```

Other examples that name it: `text-reverse`, `text-pad-left`, `text-title-case`, `enum-all-values`, `text-split`, `recipe-task-priority`, `recipe-word-frequency`, `recipe-command-line` and 108 more.
