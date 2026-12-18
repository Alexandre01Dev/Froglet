# Find the position of a value in a list

`indexOf` answers -1 when the value is absent, not null. Check it before indexing: `xs[-1]` is the last element, not an error.

Output:
```text
green at 1
pink not found
```

Not: `colors[colors.indexOf(wanted)]` — prints `green is green` / `pink is blue` instead.

Keywords: indexOf, find index, position, findIndex, index(), search, -1, lastIndexOf
