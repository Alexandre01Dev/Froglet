# Check every element on the pool and stop at the first failure

`await parallel.forEach(xs, f)` runs `f` on every element for what it does (its results are dropped) and fails with the error of the smallest index that failed. A worker cannot change your variables: report through errors or results.

Signatures:
```froglet
module std.parallel
export async fun forEach<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null)
```

Output:
```text
all valid
age -2 is out of range
```

Not: `parallel.forEach(ages, validate).detach()` — the run fails with `FLET2032: A Future failed and nothing awaited it: BadAge: age -2 is out of range`.

Keywords: parallel forEach, for each, Parallel.ForEach, validation, side effects, std.parallel
