# Check whether a value implements an interface

`thing as? Named` gives the value as a `Named`, or null when it is not one; `if (thing is Named n)` does the same in a condition and narrows `thing` inside it. A plain `as Named` fails at run time on anything else.

Output:
```text
frog nameless nameless
```

Not: `Named named = thing as Named` — fails at run time with `FLET2012: Cannot cast a 'Rock' to 'Named'.`

Keywords: as?, safe cast, is, instanceof, type test, downcast, interface check, dynamic cast
