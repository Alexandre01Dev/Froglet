# Sort strings alphabetically, ignoring case

`sort()` orders Strings by UTF-16 code unit (every capital first) and Strings cannot be compared with `<` (`FLET1224`) or `compareTo`, so a case-insensitive sort goes through lower-cased keys.

Output:
```text
[apple, Fig, pear]
```

Not: `words.sort((a, b) -> if (a.toLower() < b.toLower()) -1 else 1)` — fails at run time with `FLET2001: Operator '<' requires numeric operands, found String and String.`

Keywords: sort strings, case insensitive, compareTo, String.CASE_INSENSITIVE_ORDER, localeCompare, alphabetical, lowercase
