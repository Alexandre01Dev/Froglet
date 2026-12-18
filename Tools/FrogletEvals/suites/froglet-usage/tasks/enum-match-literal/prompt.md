# Match on specific payload values

A pattern can hold literals, `.Step(0, dy)`, and the first matching arm wins: put the most specific arms first. The compiler rejects an arm placed after one that binds every payload, like `.Step(dx, dy)`, but not after a partly literal one like `.Step(0, dy)`.

Output:
```text
stay vertical 2 horizontal 3 diagonal stop
```

Not: `.Step(0, 0)` after `.Step(0, dy)` — prints `vertical 0 vertical 2 horizontal 3 diagonal stop` instead of `stay vertical 2 horizontal 3 diagonal stop`; not `.Step(0, 0)` after `.Step(dx, dy)` — refused with `FLET1255: Enum variant 'Move.Step' is matched more than once or is unreachable after a covering arm.`; not `.Step(dx, 0)` before `.Step(0, 0)` — prints `horizontal 0 vertical 2 horizontal 3 diagonal stop` instead of `stay vertical 2 horizontal 3 diagonal stop`

Keywords: pattern matching, literal pattern, match order, payload value, switch case, destructuring
