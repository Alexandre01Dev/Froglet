# Declare a field that may be null

`String?` may hold null and starts as null when given `= null`; `??` supplies a fallback and `?.` reads through it. Null is not the empty string, so testing `== ""` misses it.

Output:
```text
Kat: no phone
Kat: 555-0101 8
```

Not: `this.phone.length` — refused with `FLET1245: Optional receiver 'String?' requires '?.' or a non-null check.`; not `if (this.phone == "")` — prints `Kat: null` instead of `Kat: no phone`

Keywords: nullable, optional, null, Option, ??, elvis operator, ?., null safety
