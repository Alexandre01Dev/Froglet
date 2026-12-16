# Use a pair of values as a map key

A record is compared by content, so a record built again finds the same entry. A List key is compared by identity, so an equal list does not find it.

Output:
```text
X
empty
```

Not: `board[[0, 1]]` (a list as a tuple key) — prints `empty` / `empty` instead.

Keywords: tuple key, composite key, pair key, record, data class key, hash, equals, Pair
