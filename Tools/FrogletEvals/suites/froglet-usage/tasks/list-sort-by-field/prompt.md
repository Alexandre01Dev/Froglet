# Sort a list of records by a field

Type the comparator's parameters: in `sort` an untyped lambda parameter is not typed from the list, so `a.score` is refused (`FLET1213: Undefined native property 'score'.`). The sort is stable.

Output:
```text
[Mo, Kat, Ada]
```

Not: `(a: Player, b: Player) -> a.score - b.score` for the highest score first — prints `[Kat, Ada, Mo]` instead.

Keywords: sortBy, sortedBy, sort by key, comparator, compareBy, key=lambda, sort objects, stable sort
