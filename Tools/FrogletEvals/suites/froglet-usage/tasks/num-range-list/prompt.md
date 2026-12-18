# Make a list of numbers from A to B by a step

`range(start, end, step)` builds a `List<Int>` and excludes `end`; `0..21` is only a loop header, not a value.

Output:
```text
[0, 5, 10, 15, 20] 5
[5, 3, 1]
```

Not: `range(0, 20, 5)` — prints `[0, 5, 10, 15] 4` where the example prints `[0, 5, 10, 15, 20] 5`.

Keywords: range, list of numbers, arange, IntStream.range, step, sequence, 0 to 20, generate list
