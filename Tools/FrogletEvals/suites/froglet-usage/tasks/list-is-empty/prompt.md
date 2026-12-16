# Create an empty list and test whether it is empty

`[]` takes its element type from the declaration. There is no `isEmpty` on a list (`FLET1213: Undefined native method 'isEmpty'.`): compare `length` with 0, because `==` on two lists compares identity.

Output:
```text
true
false [Ada]
```

Not: `names == []` — prints `false` / `false [Ada]` instead.

Keywords: empty list, isEmpty, length, size, count, len, empty array, []
