# Optional

Sources: Editors/Language/froglet-language.json (types: Optional, its documentation).

Allocation-free explicit view of T? with hasValue, value, and orElse presence operations.

No source lists its members.

## Example

Example `null-optional-type` (Tools/FrogletEvals/suites/froglet-usage/tasks/null-optional-type): Use Optional instead of a nullable type. Its output is checked by `verify`.

```froglet
Optional<Int> some = Optional<Int>(42)
Optional<Int> none = Optional<Int>()
print(some.hasValue, some.value, none.hasValue)
print(none.orElse(0))
```

Output:

```text
true 42 false
0
```
