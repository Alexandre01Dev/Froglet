# Capitalize the first letter of a string

Upper the first character with `substring(0, 1)` and keep the rest with `substring(1)`; check for an empty String first, since `substring(0, 1)` fails on it.

Output:
```text
Frog []
```

Not: `word.substring(0, 1).toUpper() + word.substring(1)` — fails when it runs: `FLET3002: substring length must remain within the String bounds.`

Keywords: capitalize, replaceFirstChar, ucfirst, first letter uppercase, title, capitalise
