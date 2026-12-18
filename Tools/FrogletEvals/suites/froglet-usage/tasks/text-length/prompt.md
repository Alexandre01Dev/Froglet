# Get the length of a string

`s.length` is a property: `"café".length()` is refused with `FLET1213: Undefined native method 'length'.` `len(s)` is the same number. It counts UTF-16 code units: an accented letter counts 1, an emoji 2. `utf8Length` is the size in bytes.

Output:
```text
4 4 5
2 4
```

Not: `toUtf8(word).length` — prints `5 4 5` where the example prints `4 4 5`.

Keywords: length, len, size, count characters, strlen, length(), utf8, bytes
