# Count down from 5 to 1

A range goes down only with a negative `step`; `5..0` without one runs zero times instead of failing. The end is excluded, so stop at 0 to print 1.

Output:
```text
5
4
3
2
1
liftoff
```

Not: `for (i in 5..0)` (`5 downTo 1` does not parse) — prints `liftoff` instead.

Keywords: downTo, countdown, reverse range, backwards, range(5, 0, -1), negative step, reversed
