# Declare a helper function inside another function

A `fun` inside a function body is a local function, visible only there and only after its declaration, so declare it before the code that calls it.

Output:
```text
1 odd, 2 even, 3 odd
```

Not: the local `fun describe` declared after the loop that calls it — refused with `FLET1204: Undefined function 'describe'.`

Keywords: local function, nested function, inner function, helper, closure, private helper
