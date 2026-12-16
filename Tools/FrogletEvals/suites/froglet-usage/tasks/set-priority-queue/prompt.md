# Take items in priority order (priority queue)

`PriorityQueue<T>` pops the lowest priority number first (a min-heap), and equal priorities in insertion order. It cannot be iterated (`FLET1219`): pop it.

Output:
```text
outage
email
backup
```

Not: `jobs.push("outage", 5)` for the most urgent job — prints `backup` / `email` / `outage` instead.

Keywords: priority queue, heap, min-heap, heapq, PriorityQueue, poll, peek, scheduling, Dijkstra
