# Turn an enum into text and back

`str(level)` and `"${level}"` give the case's name; there is no `.name` and no `valueOf`, so parsing is a `match` on the string. A nullable result prints through interpolation.

Output:
```text
High level Mid
Low null
```

Not: `Level.High.name` — refused with `FLET1213: Undefined native property 'name'.`; not `Level.valueOf(text)` — refused with `FLET1202: Undefined name 'Level'.`; not `_ => Level.Low` — prints `Low Low` instead of `Low null`

Keywords: enum name, toString, valueOf, parse enum, enum from string, name(), Enum.Parse
