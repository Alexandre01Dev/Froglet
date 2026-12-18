# Make sure cleanup runs on every exit with defer

`defer statement` runs that statement when the function exits by any path: a normal `return`, an early return from `?`, or a thrown error.

Output:
```text
lock
unlock
Ok(download + unpack)
lock
unlock
Err(unpack failed)
```

Not: `print("unlock")` just before the last `return` — prints `Err(unpack failed)` instead of `unlock`

Keywords: defer, cleanup, finally, using, with statement, RAII, scope exit
