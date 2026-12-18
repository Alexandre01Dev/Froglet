# Compare values of a generic type

A type parameter has no bounds and no operators: `a > b` on `T` is refused and `<T: Comparable>` does not parse. Take the comparison as a function argument.

Output:
```text
9
axolotl
```

Not: `if (item > top)` — refused with `FLET1224: Operator '>' requires numeric operands, but found 'T' and 'T'.`; not `fun best<T: Comparable>(...)` — refused with `FLET1103: Expected GreaterToken, found ColonToken.`

Keywords: generic constraint, Comparable, bounded type, where T, compareTo, max, type bound
