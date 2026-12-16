# Add a condition to a match arm (no guards)

Arms take no `if` guard: bind the payload and decide with an `if` expression inside the arm, testing the strongest condition first.

Output:
```text
hot mild cold unknown
```

Not: `.Temp(t) if t > 30 => "hot"` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `t > 15` tested before `t > 30` — prints `mild mild cold unknown` instead of `hot mild cold unknown`

Keywords: guard, when guard, case if, pattern guard, where clause, conditional arm
