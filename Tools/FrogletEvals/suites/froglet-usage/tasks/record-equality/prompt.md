# Compare two records by value

`==` on records compares every field, so two separately built records with the same values are equal and `contains` finds them. A class compares identity instead.

Output:
```text
true false
true
```

Not: a `class Card` without `equals` and `hashCode` — prints `false false` instead of `true false`

Keywords: equality, ==, value equality, structural equality, equals, data class, compare objects
