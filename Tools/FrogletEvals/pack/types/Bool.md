# Bool

Sources: Editors/Language/froglet-language.json (types: Bool, its documentation).

Boolean value.

No source lists its members.

## Example

Example `num-even-odd` (Tools/FrogletEvals/suites/froglet-usage/tasks/num-even-odd): Check whether a number is even or odd. Its output is checked by `verify`.

```froglet
fun isOdd(n: Int): Bool {
    return n % 2 != 0
}
print(isOdd(3), isOdd(-3), isOdd(4))
```

Output:

```text
true true false
```

Other examples that name it: `text-is-blank`, `text-null-or-empty`, `num-float-compare`, `list-equal-contents`, `record-declare`, `enum-plain`, `text-contains-ignore-case`, `fn-overload` and 19 more.
