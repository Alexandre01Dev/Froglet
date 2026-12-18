# Compute the mean, median and standard deviation of numbers

Sort a copy (`values[:]`) for the median so the caller's list stays as it was, take the middle pair when the count is even, and use `math.sqrt` from `std.math` for the deviation.

Signatures:
```froglet
module std.math
export fun sqrt(x: Float): Float
```

Output:
```text
3.5 3 2.29128784747792 [4, 1, 7, 2]
5 2
```

Not: `the middle of values without sorting` — prints `3.5 4 2.29128784747792 [4, 1, 7, 2]` instead of `3.5 3 2.29128784747792 [4, 1, 7, 2]`.

Keywords: mean, median, standard deviation, statistics, average, numpy, statistics.median, sort copy, std.math
