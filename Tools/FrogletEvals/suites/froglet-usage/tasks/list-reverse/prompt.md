# Reverse a list

There is no `reverse()` or `reversed()` (`FLET1213`): `xs[::-1]` is a new reversed list. A backward index loop must end at -1, since the end of a range is excluded.

Output:
```text
[3, 2, 1] [1, 2, 3]
```

Not: `for (i in xs.length - 1..0 step -1)` — prints `[3, 2] [1, 2, 3]` instead.

Keywords: reverse, reversed, [::-1], backwards, invert order, Collections.reverse, asReversed
