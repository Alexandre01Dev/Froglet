# Check whether a map has a key

`containsKey(key)` answers whether the key is there. Testing the value of `get(key)` in an `if` treats a stored 0, "" or empty list as missing, since those are false in a condition.

Output:
```text
pears true
kiwis false
```

Not: `if (stock.get(fruit))` — prints `pears false` / `kiwis false` instead.

Keywords: containsKey, has, in, key exists, hasOwnProperty, has_key, ContainsKey, contains
