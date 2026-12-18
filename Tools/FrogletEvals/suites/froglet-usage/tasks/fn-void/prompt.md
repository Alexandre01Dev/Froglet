# Write a function that returns nothing

Leave out the return type (or write `: Void`); such a function returns null. The last expression of a body is not its value: without `return`, a function with no declared type returns null.

Output:
```text
[report] start
42
```

Not: `fun report(label: String): Unit` — refused with `FLET1214: Unknown type 'Unit'.`; not `void report(String label)` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `fun double(x: Int) { x * 2 }` — prints `null` instead of `42`

Keywords: void, Unit, no return value, procedure, None, implicit return, last expression
