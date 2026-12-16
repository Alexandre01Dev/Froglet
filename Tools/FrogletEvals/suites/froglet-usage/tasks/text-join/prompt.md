# Join a list of strings with a separator

`join` is a method of the List and takes the separator (Python's `", ".join(list)` is refused with `FLET1218: Type 'String' has no method 'join'.`); `join()` alone puts nothing between.

Output:
```text
Ada, Grace, Alan
AdaGraceAlan
[]
```

Not: `line += name + ", "` — prints `Ada, Grace, Alan,` where the example prints `Ada, Grace, Alan`.

Keywords: join, joinToString, implode, String.join, concatenate list, separator, delimiter
