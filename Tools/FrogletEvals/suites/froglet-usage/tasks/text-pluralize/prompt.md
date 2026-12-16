# Choose singular or plural in a message

`if` is an expression and fits inside `${}`; only exactly 1 is singular, so `0 items` needs `n == 1`, not `n > 1`.

Output:
```text
0 items 1 item 2 items
```

Not: `if (n > 1) "s" else ""` — prints `0 item 1 item 2 items` where the example prints `0 items 1 item 2 items`.

Keywords: plural, pluralize, singular, ternary, conditional text, if expression, ?:
