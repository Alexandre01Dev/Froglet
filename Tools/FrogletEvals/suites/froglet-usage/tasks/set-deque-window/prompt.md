# Keep only the last n values (a sliding window)

A `Deque` adds at the back and drops from the front in constant time; trim after adding so the window never holds more than n.

Output:
```text
Deque[3, 4, 5]
```

Not: `recent.popFront()` before `recent.pushBack(x)` — prints `Deque[2, 3, 4, 5]` instead.

Keywords: sliding window, last n, ring buffer, bounded queue, Deque, maxlen, history, circular buffer
