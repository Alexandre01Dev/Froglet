# Concatenate strings

`+` joins two Strings and nothing else: a number goes through `str(n)` (or interpolation) first. With known types the compiler refuses `"Total: " + 3` with `FLET1224: Operator '+' requires two numbers or two Strings, but found 'String' and 'Int'.`; in an unannotated function the same mistake only fails when it runs.

Output:
```text
Ada Lovelace
Total: 3
```

Not: `"Total: " + count` — fails when it runs: `FLET2001: Operator '+' requires numeric operands, found String and Integer.`

Keywords: concatenate, concat, join, plus, +, append, string addition, str
