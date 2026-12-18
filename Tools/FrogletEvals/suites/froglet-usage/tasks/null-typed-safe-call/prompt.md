# Call a method on a value read with get

Give the variable its `?` type before using `?.` and `??` on it: on an untyped `var`, `value?.length ?? -1` fails at run time when the value is null.

Output:
```text
mon 3
tue -1
```

Not: `var note = notes.get(day)` then `note?.length ?? -1` — fails at run time with `FLET2005: Expected a value of type 'Any', found 'Null'.`

Keywords: safe call, ?., ??, get, nullable, var, type annotation, optional chaining
