# Create a set and add values to it

`Set<T>()` makes an empty set (there is no set literal: `{}` is the empty map). `add` answers whether the value was new, and the set keeps insertion order.

Output:
```text
true true false
Set{home, park} 2
```

Not: `List<String> seen = []` with `add` for unique values — prints `[home, park, home] 3` instead.

Keywords: set, HashSet, setOf, mutableSetOf, unique values, add, set(), Set<T>, no duplicates
