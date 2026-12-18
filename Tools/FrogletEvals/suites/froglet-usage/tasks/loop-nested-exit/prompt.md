# Leave two nested loops at once

There are no labels (`break@outer` does not parse): put the loops in a function and `return`. A plain `break` only leaves the inner loop.

Output:
```text
1 + 6
```

Not: `break` in the inner loop — prints `4 + 3` instead.

Keywords: labeled break, break outer, nested loops, break@outer, goto, exit both loops, return from loop
