# Add up a function over a range of indices in parallel

`parallel.sum(n, f, from: a)` is the exact Int sum of `f(i)` for i from `a` up to `n`, with `n` excluded as in `a..n`: to include 100, pass 101.

Signatures:
```froglet
module std.parallel
export async fun sum(n: Int, f: worker fun(Int): Int, from: Int = 0, on: Pool? = null, limit: Int = 0, chunk: Int = 0, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): Int
```

Output:
```text
385 338350 1
```

Not: `parallel.sum(last, f, from: 1)` — prints `285 328350 0` instead of `385 338350 1`.

Keywords: parallel sum, reduce, sum over range, parallel reduction, rayon sum, Parallel.For, std.parallel
