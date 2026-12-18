# Use a record as a map key

Records hash and compare by value, so an equal record built later finds the same map entry or set element. A plain class key is found only through the very same object.

Output:
```text
1 O
```

Not: a plain `class Cell` as the key — fails at run time with `FLET2502: Map does not contain key '<Cell #4>'.`

Keywords: map key, dictionary key, composite key, hash, tuple key, set of records, HashMap
