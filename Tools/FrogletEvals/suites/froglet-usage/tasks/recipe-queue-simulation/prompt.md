# Simulate customers waiting in a queue

`Deque` with `pushBack` and `popFront` is Froglet's queue (there is no `Queue` type). Each customer starts when they arrive or when the counter is free, whichever is later.

Output:
```text
Ann waits 0, leaves at 5
Bob waits 4, leaves at 8
Cy waits 0, leaves at 14
```

Not: `var start = clock` — prints `Cy waits -4, leaves at 10` instead of `Cy waits 0, leaves at 14`.

Keywords: queue, Deque, FIFO, simulation, bank queue, pushBack, popFront, ArrayDeque, collections.deque
