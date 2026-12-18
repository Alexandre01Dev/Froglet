# Turn a thrown error into a Result

Catch the error and return `Err(e)`; `Result<T, Error>` keeps the code and message for the caller to match.

Output:
```text
value 20
error FLET2501
```

Not: `runCatching(...)` — refused with `FLET1204: Undefined function 'runCatching'.`; not `return Ok(0)` in the `catch` — prints `value 0` instead of `error FLET2501`

Keywords: runCatching, Try, catch to Result, exception to value, Result.failure, wrap exception
