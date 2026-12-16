# Capture a loop variable in a lambda

A `for` loop gives each iteration its own variable, but a `while` loop's counter is one variable shared by every lambda that captures it. Copy it into a variable declared inside the loop body.

Output:
```text
0 10 20
```

Not: `getters.add(fun(): Int => i * 10)` in a `while` loop — prints `30 30 30` instead of `0 10 20`

Keywords: closure in loop, captured loop variable, late binding, var capture, lambda in loop, IIFE
