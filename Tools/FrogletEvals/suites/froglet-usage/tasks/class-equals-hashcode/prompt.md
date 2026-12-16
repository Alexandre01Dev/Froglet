# Compare two objects by value (equals and hashCode)

`==` on objects compares identity unless the class declares `equals(other: Self): Bool` and `hashCode(): Int` together, with exactly these signatures; `contains` and map keys then use them too.

Output:
```text
true false
true
```

Not: `override fun equals(other: Any): Bool` — refused with `FLET1409: Value method 'Money.equals' must have signature equals(other: Money): Bool.`; not a class without `equals` and `hashCode` — prints `false false` instead of `true false`

Keywords: equals, hashCode, __eq__, __hash__, value equality, IEquatable, ==, data class
