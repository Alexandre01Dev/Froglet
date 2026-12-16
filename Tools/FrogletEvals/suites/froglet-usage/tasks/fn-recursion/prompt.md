# Write a recursive function (and memoize it)

A function can call itself, and top-level functions can be called before their declaration. Keep results in a map when the same calls repeat: the naive version below runs out of the grader's instruction budget.

Output:
```text
55 102334155
```

Not: the same `fib` without the `known` map — fails at run time with `FLET5001: Instruction budget of 5000000 was exceeded.`

Keywords: recursion, recursive function, memoization, cache, lru_cache, fibonacci, dynamic programming
