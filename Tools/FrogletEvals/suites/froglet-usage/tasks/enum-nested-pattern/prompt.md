# Match a record inside an enum payload

Patterns nest: `.Dot(Point { x: 0, y: 0 })` tests the record held by the case. A record pattern tests only the fields it names, so `Point { x: 0 }` matches any `y`.

Output:
```text
dot at the origin
dot at 0,5
line from the origin to Point(4, 4)
line
```

Not: `.Dot(p)` before `.Dot(Point { x: 0, y: 0 })` — refused with `FLET1255: Enum variant 'Mark.Dot' is matched more than once or is unreachable after a covering arm.`; not `.Dot(Point { x: 0 }) => "dot at the origin"` — prints `dot at the origin` instead of `dot at 0,5`

Keywords: nested pattern, deep match, destructuring, record in enum, pattern matching, case class
