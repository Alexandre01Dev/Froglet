# Handle every case of an enum with match

A `match` over an enum must list every case, which the compiler checks; where the enum type is known, a case can be written `.Red`. A final `_` arm turns that check off and silently takes any case you forgot.

Output:
```text
Green Yellow Red
```

Not: a match without the `.Green` arm — refused with `FLET1254: Match on 'Light' is not exhaustive; missing: Green.`; not `when (light) { Light.Red -> Light.Green ... }` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `_ => .Red` in place of the last two arms — prints `Green Red Red` instead of `Green Yellow Red`

Keywords: match, switch, when, exhaustive, pattern matching, enum cases, case analysis
