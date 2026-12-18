# Get the rest of a string from a position

`substring(start)` with one argument runs to the end; a start equal to the length gives `""`. Strings have no slice syntax: `s[6:]` compiles but fails when it runs.

Output:
```text
ada/notes.txt
[]
```

Not: `path[6:]` — fails when it runs: `FLET2503: Type 'String' does not support slicing.`

Keywords: substring, rest, tail, drop, slice, s[n:], from index, suffix
