# Run two independent computations at the same time

In `pool together { var a = f(); var b = g() }` each statement is a task run on the pool; the variables exist after the block, once both tasks are done.

Output:
```text
1000 multiples of 3, 600 multiples of 5
```

Not: `var fives = countMultiples(3, 3000) and var threes = countMultiples(5, 3000)` — prints `600 multiples of 3, 1000 multiples of 5` instead of `1000 multiples of 3, 600 multiples of 5`.

Keywords: pool together, fork join, structured concurrency, parallel tasks, invokeAll, asyncio.gather, coroutineScope, std.parallel
