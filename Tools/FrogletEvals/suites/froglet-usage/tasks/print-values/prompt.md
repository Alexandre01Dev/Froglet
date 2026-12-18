# See what print shows for each kind of value

Ints and Floats in their shortest form, Bools as `true`/`false`, Strings without quotes, Maps with their keys, nested collections inline. Python's `True` is refused with `FLET1202: Undefined name 'True'.` Rust's and C#'s `{}` placeholders are plain text.

Output:
```text
42 -0.5 2 true text
[1, 2] {name: Ada, tags: [x]}
[[1], []] {}
```

Not: `print("{} {} {} {} {}", 42, -0.5, 2.0, true, "text")` — prints `{} {} {} {} {} 42 -0.5 2 true text` where the example prints `42 -0.5 2 true text`.

Keywords: print, display, repr, toString, console.log, output format, values
