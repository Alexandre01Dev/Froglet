# Compare records that hold lists

Record equality is shallow: a `List` field is compared by identity, so two records holding equal but separate lists are not `==`. Compare the lists element by element.

Output:
```text
true false
```

Not: `return a == b` — prints `false false` instead of `true false`

Keywords: shallow equality, deep equality, list field, record equality, contentEquals, deep compare
