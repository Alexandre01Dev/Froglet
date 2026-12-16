# Replace every occurrence of a substring

`replace(old, new)` replaces every occurrence, ordinal and case-sensitive, and takes plain text, not a regular expression as Java's `replaceAll` does.

Output:
```text
one frog, two frog
one fish, two fish
```

Not: `text.replace("f.sh", "frog")` — prints `one fish, two fish` where the example prints `one frog, two frog`.

Keywords: replace, replaceAll, substitute, sub, gsub, str.replace, swap text
