# Put quotes, tabs, backslashes or a dollar sign in a string

Escapes are `\"`, `\t`, `\n`, `\\` and `\$`. A Windows path needs doubled backslashes: in `"C:\new"` the `\n` is a line break.

Output:
```text
She said "hi"
col1	col2
C:\new\table
cost: $5, or 5 dollars
```

Not: `"C:\new\table"` — prints `C:` where the example prints `C:\new\table`.

Keywords: escape, backslash, quote, tab, newline, \n, \t, dollar sign, Windows path
