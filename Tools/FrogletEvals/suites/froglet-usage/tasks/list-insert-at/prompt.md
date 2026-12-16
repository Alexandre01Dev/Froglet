# Insert an element at a position in a list

Lists have no `insert` (`FLET1218: Type 'List<Int>' has no method 'insert'.`): build the new list from the slice before the position, the new value, and the slice after it.

Output:
```text
[10, 20, 25, 30, 40]
```

Not: `xs[2] = 25` — prints `[10, 20, 25, 40]` instead.

Keywords: insert, add at index, splice, insert(index, value), add(index, element), list.insert
