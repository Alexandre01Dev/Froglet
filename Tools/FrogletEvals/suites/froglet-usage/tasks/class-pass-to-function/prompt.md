# Change an object inside a function

A function that receives an object receives that object, not a copy, so its changes are seen by the caller. A `struct` is copied instead, so the same code changes only the copy.

Output:
```text
7
```

Not: `struct Score { var points: Int = 0 }` — prints `0` instead of `7`

Keywords: pass by reference, mutate argument, object reference, side effect, struct, value type
