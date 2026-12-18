# Loop over the elements of a list

`for (name in names)` visits each element in order. In a String, `${name}` interpolates; `$name` without braces stays literal text.

Output:
```text
Hello, Ada
Hello, Kat
```

Not: `"Hello, $name"` — prints `Hello, $name` / `Hello, $name` instead.

Keywords: for each, forEach, for in, for of, iterate, loop list, string template, interpolation
