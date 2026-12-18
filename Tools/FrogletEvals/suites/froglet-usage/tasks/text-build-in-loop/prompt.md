# Build a string piece by piece in a loop (StringBuilder)

There is no StringBuilder: add the pieces to a `List<String>` and `join` once, which also puts the separators only between pieces.

Output:
```text
#1 #2 #3 #4 #5
```

Not: `line += " #${i}"` — prints ` #1 #2 #3 #4 #5` where the example prints `#1 #2 #3 #4 #5`.

Keywords: StringBuilder, buildString, append, accumulate, concatenate in loop, string buffer, join
