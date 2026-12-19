# Write a condition without parentheses

Before a block, the parentheses around the condition of `if`, `else if` and `while`, and around the header of `for ... in`, may be left out: `if x > 0 {` is `if (x > 0) {`. A project that wants them everywhere writes `syntax.deny = [shortcuts.bare-condition]` in its project.pad.

Output:
```text
3 positive
-1 negative
0 zero
[3, 2, 1]
```

Keywords: if without parentheses, bare condition, while without parentheses, for x in xs, condition parentheses, optional parentheses
