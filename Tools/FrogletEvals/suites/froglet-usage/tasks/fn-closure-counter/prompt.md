# Keep state in a closure

A lambda captures the variables around it, not their values: `count` lives on between calls, and every `makeCounter()` call makes a fresh one. A variable declared inside the lambda restarts at each call.

Output:
```text
3 1
```

Not: `var count = 0` inside the returned lambda — prints `1 1` instead of `3 1`

Keywords: closure, captured variable, state, counter, generator, nonlocal, function factory
