# Compute f(i) for a range of indices in parallel

`parallel.range(n, f, from: a)` gives `f(i)` for i from `a` up to `n` excluded, in index order. `n` is where the range ends, not how many values it has.

Signatures:
```froglet
module std.parallel
export async fun range<R>(n: Int, f: worker fun(Int): R, from: Int = 0, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>
```

Output:
```text
[row 5: 50, row 6: 60, row 7: 70]
[row 0: 0, row 1: 10]
```

Not: `parallel.range(end - first, row, from: first)` — prints `[]` instead of `[row 5: 50, row 6: 60, row 7: 70]`.

Keywords: parallel range, parallel for, Parallel.For, prange, index loop, rayon into_par_iter, std.parallel
