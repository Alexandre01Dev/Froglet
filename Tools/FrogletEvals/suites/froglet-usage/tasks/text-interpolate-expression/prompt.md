# Put an expression inside a string template

Any expression fits between `${` and `}`: arithmetic, calls, even another string literal. Python's f-string braces without the `$` are plain text.

Output:
```text
Total: 12
Shout: FROG, items: 3
```

Not: `"Total: {price * count}"` — prints `Total: {price * count}` where the example prints `Total: 12`.

Keywords: interpolation, expression, f-string, template literal, ${}, format, String.format
