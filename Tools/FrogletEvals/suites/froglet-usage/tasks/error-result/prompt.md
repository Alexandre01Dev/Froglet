# Return a success or an error value (Result)

`Result<T, E>` takes two type arguments; return `Ok(value)` or `Err(reason)`. A Result prints as `Ok(3)` or `Err(...)` and compares with `==`.

Output:
```text
Ok(3) Err(cannot divide 1 by zero) true
```

Not: `Result<Int>` — refused with `FLET1258: Result requires exactly two type arguments: Result<T, E>.`; not no `b == 0` check before `Ok(a / b)` — fails at run time with `FLET2002: Division by zero.`

Keywords: Result, Either, Ok, Err, error value, expected failure, Try, Option
