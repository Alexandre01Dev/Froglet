# Sort a list of records by a field

`sort` takes a comparator, `fun(a, b): Int`, negative when `a` comes first; it sorts in place and returns nothing, so clone the list first to keep the caller's order.

Output:
```text
[Runner(Kat, 48), Runner(Ada, 50), Runner(Mo, 52)]
Mo
```

Not: `sorted.sortBy(r -> r.time)` — refused with `FLET1213: Undefined native method 'sortBy'.`; not `sorted.sort()` — refused with `FLET1249: sort() orders numbers or Strings, so it cannot order the 'Runner' values of this List; give it a comparator: sort(fun(a: Runner, b: Runner): Int { ... }).`; not `var sorted = runners` without `.clone()` — prints `Kat` instead of `Mo`

Keywords: sort, sortBy, sortedBy, comparator, compareTo, order by, key function, sorted
