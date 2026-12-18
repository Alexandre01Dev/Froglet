# Cast a value only when it has the right type

`value as? T` answers the value as a `T`, or null when it is not one; `value as T` stops the program instead.

Output:
```text
FROG
(not text)
TOAD
```

Not: `v as String` — fails at run time with `FLET2012: Cannot cast an 'Int' to 'String'.`

Keywords: as?, safe cast, instanceof, is, type check, dynamic cast, try cast, downcast
