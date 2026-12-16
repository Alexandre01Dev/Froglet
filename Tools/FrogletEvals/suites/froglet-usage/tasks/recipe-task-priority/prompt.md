# Process tasks in order of priority

`PriorityQueue<T>` pops the lowest priority number first, and equal priorities in the order they were pushed; it cannot be iterated, so drain it with `pop()` while `length > 0`.

Output:
```text
[fire (9), bug (5), email (1), 1 more waiting]
[]
```

Not: `queue.push(t, t.urgency)` — prints `[email (1), lunch (1), bug (5), 1 more waiting]` instead of `[fire (9), bug (5), email (1), 1 more waiting]`.

Keywords: priority queue, heap, min-heap, PriorityQueue, heapq, scheduling, task queue, urgency
