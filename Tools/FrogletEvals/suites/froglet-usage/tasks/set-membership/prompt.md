# Check membership quickly with a set built from a list

`list.toSet()` builds the set in one call (`Set<String>(list)` is refused: `FLET1205: Set expects at most 0 argument(s), but received 1.`); `contains` is then constant time.

Output:
```text
hello false
scam true
```

Not: `var banned = "spam scam"` with `banned.contains(word)` — prints `hello false` / `scam true` / `am true` instead.

Keywords: contains, membership, in, toSet, set(list), lookup, HashSet contains, has
