# Tell a missing key from a stored default value

`get(key)` alone returns `V?`: null means the key is missing, while a fallback with `get(key, 0)` cannot tell a missing key from a stored 0.

Output:
```text
pears: 0
kiwis: unknown
```

Not: `stock.get(fruit, 0) == 0` as the missing test — prints `pears: unknown` / `kiwis: unknown` instead.

Keywords: get, nullable, V?, missing key, null, Optional, containsKey, getOrNull
