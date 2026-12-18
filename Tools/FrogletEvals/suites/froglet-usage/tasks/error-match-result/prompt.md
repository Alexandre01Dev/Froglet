# Get the value out of a Result

A Result has no `unwrap`, `isOk` or `value`: `match` it, with an `Ok(v)` arm and an `Err(e)` arm, as an expression that gives a value for both.

Output:
```text
30 0
refused: negative age
```

Not: `parseAge(n).unwrap()` — refused with `FLET1213: Undefined native method 'unwrap'.`; not `if (r is Ok)` — refused with `FLET1214: Unknown type 'Ok'.`

Keywords: unwrap, getOrElse, getOrDefault, match Result, isOk, value, fold, handle error
