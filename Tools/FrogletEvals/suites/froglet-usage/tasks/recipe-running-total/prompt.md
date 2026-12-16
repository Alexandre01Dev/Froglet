# Compute running totals and a moving average of a list

Keep an accumulator outside the loop and append it at each step; for a moving average over a window, subtract the value that leaves the window. Divide as Floats: `sum / window` between Ints truncates.

Output:
```text
[3, 4, 8, 9, 14]
[2, 2.5, 2.5, 3] []
```

Not: `averages.add(Float(sum / window))` — prints `[2, 2, 2, 3] []` instead of `[2, 2.5, 2.5, 3] []`.

Keywords: running total, cumulative sum, prefix sum, itertools.accumulate, scan, moving average, sliding window
