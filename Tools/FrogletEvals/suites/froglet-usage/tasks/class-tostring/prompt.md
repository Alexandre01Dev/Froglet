# Control how an object prints (toString)

`fun toString(): String` decides what `print`, interpolation and printed lists show. It is found by name: write it without `override`, and a Python `__str__` is just another method.

Output:
```text
(2, 3)
at (2, 3) [(2, 3), (0, 0)]
```

Not: `override fun toString(): String` — refused with `FLET1430: Method 'Point.toString' is marked override but no inherited method was found.`; not `fun __str__(): String` — prints `<Point #1>` instead of `(2, 3)`

Keywords: toString, __str__, __repr__, ToString, description, print object, string representation
