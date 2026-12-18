# Remove a value from a list

Lists have no `remove(value)` (`FLET1218: Type 'List<String>' has no method 'remove'.`): find the index with `indexOf`, which answers -1 for a missing value, and check it before `removeAt`, since `removeAt(-1)` removes the last element.

Output:
```text
[red, blue]
```

Not: `tags.removeAt(tags.indexOf(tag))` — prints `[red]` instead.

Keywords: remove value, remove(element), delete item, indexOf, removeAt, list.remove(x), splice
