# Check whether a list contains a value

`contains` compares with `==`; `indexOf` gives the first position or -1, and the first position is 0, so test `>= 0`.

Output:
```text
true false
true false
```

Not: `fruits.indexOf("apple") > 0` — prints `true false` / `false false` instead.

Keywords: contains, includes, in, membership, has, exists, indexOf, any
