# Compare two strings for equality, ignoring case

`==` compares contents (Java's `a.equals(b)` is refused with `FLET1213: Undefined native method 'equals'.`) and is case-sensitive; lower both sides to ignore case.

Output:
```text
false
true
```

Not: `a.toLower() == b` — prints `false` where the example prints `true`.

Keywords: equals, equalsIgnoreCase, ==, compare strings, case-insensitive, casefold, string equality
