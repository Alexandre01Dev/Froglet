# Check an object's class at run time (is, as?, match)

`x is Dog` tests a class, `if (x is Dog d)` also names it, `x as? Dog` gives null when it is not one, and a `match` on types needs a final catch-all arm. In an `if` chain, test the most specific class first.

Output:
```text
woof silence
woof
true
```

Not: `pet instanceof Dog` — refused with `FLET1103: Expected CloseParenthesisToken, found IdentifierToken.`; not a type `match` with only a `Dog dog` arm — refused with `FLET1250: A match on types requires '_': Froglet classes are open, with no sealed hierarchy, so arms cannot list every subclass. Add a '_' arm, or use an enum for a closed set of cases.`; not `if (pet is Pet)` tested before `if (pet is Dog dog)` — prints `silence silence` instead of `woof silence`

Keywords: is, instanceof, as?, type check, downcast, smart cast, pattern matching, isinstance
