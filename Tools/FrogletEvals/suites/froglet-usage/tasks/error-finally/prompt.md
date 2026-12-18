# Run cleanup code whether or not an error happens

A `finally` block runs when the `try` block returns normally, returns early or throws. Cleanup written after the `try` is skipped when an error leaves the function.

Output:
```text
open good
close good
4
open broken
close broken
caught PARSE
```

Not: a `try` with neither `catch` nor `finally` — refused with `FLET1108: A try statement requires at least one catch or a finally block.`; not `print("close", name)` after the code that throws — prints `caught PARSE` instead of `close broken`

Keywords: finally, cleanup, try finally, ensure, resource cleanup, always run
