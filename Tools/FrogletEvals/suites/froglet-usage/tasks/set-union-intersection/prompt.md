# Compute the union and intersection of two sets

Sets have no `union` or `intersect` (`FLET1213: Undefined native method 'union'.`) and no `clone()` (`FLET1623`): filter for the intersection, and copy with `toList().toSet()` before adding for the union.

Output:
```text
Set{2, 3} Set{1, 2, 3, 4} Set{1, 2, 3}
```

Not: `Set<Int> either = a` — prints `Set{2, 3} Set{1, 2, 3, 4} Set{1, 2, 3, 4}` instead.

Keywords: union, intersect, intersection, set operations, |, &, addAll, retainAll, combine sets
