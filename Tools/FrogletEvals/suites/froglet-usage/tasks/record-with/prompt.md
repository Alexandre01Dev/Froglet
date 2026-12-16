# Change one field of a record (copy with a change)

Record fields cannot be assigned. `hero with { level: 2 }` returns a new record with that field changed and leaves the original alone, so the result must be kept.

Output:
```text
Hero(Kat, 1) Hero(Kat, 2)
```

Not: `hero.level = hero.level + 1` — refused with `FLET1274: Record field 'level' is immutable; use 'with' to copy-update it.`; not `hero.copy(level = hero.level + 1)` — refused with `FLET1202: Undefined name 'level'.`; not `hero with { ... }` as a statement, then `return hero` — prints `Hero(Kat, 1) Hero(Kat, 1)` instead of `Hero(Kat, 1) Hero(Kat, 2)`

Keywords: copy, with, copy(), immutable update, dataclasses.replace, spread, record update
