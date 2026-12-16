# Keep a running total across a loop

Declare the accumulator before the loop: a `var` declared in the body starts again on every pass.

Output:
```text
5
15
35
```

Not: `var total = 0` inside the loop — prints `5` / `10` / `20` instead.

Keywords: running total, accumulate, sum in loop, cumulative, scan, prefix sum, counter
