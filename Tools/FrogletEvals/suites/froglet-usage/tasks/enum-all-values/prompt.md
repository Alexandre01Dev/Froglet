# List every value of an enum

There is no `values()` or `entries`: keep the cases in a list yourself, next to the enum. Remember that `0..n` already stops before `n`.

Output:
```text
1:Clubs 2:Diamonds 3:Hearts 4:Spades
4
```

Not: `Suit.values()` — refused with `FLET1202: Undefined name 'Suit'.`; not `Suit.entries` — refused with `FLET1202: Undefined name 'Suit'.`; not `for (i in 0..allSuits.length - 1)` — prints `1:Clubs 2:Diamonds 3:Hearts` instead of `1:Clubs 2:Diamonds 3:Hearts 4:Spades`

Keywords: values(), entries, iterate enum, all cases, CaseIterable, Enum.GetValues, enum list
