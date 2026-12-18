# Log an error and let it continue upwards

Inside a `catch`, a bare `throw;` rethrows the same error to the caller. Without it the error stops there and the caller never hears of it.

Output:
```text
log: DISK
handled above: sector unreadable
```

Not: a `catch` that logs and does not `throw;` — prints `finished` instead of `handled above: sector unreadable`

Keywords: rethrow, throw;, raise, propagate exception, catch and rethrow, log and rethrow
