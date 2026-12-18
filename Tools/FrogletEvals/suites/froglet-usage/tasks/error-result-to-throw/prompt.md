# Turn a Result into a thrown error

`throw` is an expression, so an `Err` arm can throw while the `Ok` arm gives the value. A fallback value instead hides the error.

Output:
```text
8080
RESULT bad port 70000
```

Not: `Err(message) => -1` — prints `-1` instead of `RESULT bad port 70000`

Keywords: unwrap, getOrThrow, expect, Result to exception, orElseThrow, convert error
