# std.parallel

Source: Bundled/std.parallel/project.pad. Data-parallel loops on a pool of workers: map, forEach, range, sum and all, with a shared pool. Modules: `std.parallel`. Tiers: vm.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.parallel/lower.flet (exported declarations):

- `fun lower(text: String, file: String, where: String): String`: Lowers one `pool` construct; see the head of this file.

From Bundled/std.parallel/parallel.flet (exported declarations):

- `enum Order { Input, Completion }`: The order of a call's results: the order of its input (the default), or the order its chunks completed in.
- `record Pool { lease: WorkerChannel<Any> }`: A pool of workers. Calls without `on:` share one, made with cpuCount() workers on first use and reused; `pool(n)` makes a dedicated one. Its workers end when the program has nothing left to do, or at `shutdown(pool)`.
- `record CancelToken { signal: WorkerChannel<Any> }`: What `cancel(token)` stops: every call given `cancel: token` stops between two elements and fails with the error Cancelled.
- `fun pool(size: Int): Pool`: A dedicated pool of `size` workers, started on its first call. Its workers end when the program has nothing left to do, or at `shutdown(pool)`. Examples: `std-parallel-pool`.
- `fun poolOf(value: Any): Pool`: What `pool(x) for` and `pool(x) together` run on: `x` itself when it is a Pool, else a pool of `x` workers, made once for each size and reused.
- `fun taskResult(results: List<Any?>, index: Int)`: What task `index` of a `pool together` block gave, for the `var` it binds: left unannotated, as Channel.receive is, so that it is what the task returned, whatever the variable's type.
- `fun threads(n: Int)`: Sizes the shared pool: `n` workers from its next call on (0: cpuCount()). A pool already started stops first. Call it before the calls it should affect: it waits for the shared pool to be free.
- `fun shutdown(pool: Pool)`: Stops a pool's workers once the calls using it are done; its next call starts them again. Examples: `std-parallel-pool`.
- `fun cancelToken(): CancelToken`: A token for `cancel:`. `cancel(token)` stops the calls given it. Examples: `std-parallel-cancel`.
- `fun cancel(token: CancelToken)`: Stops every call given `cancel: token`, between two elements; they fail with the error Cancelled. Examples: `std-parallel-cancel`.
- `fun isCancelled(token: CancelToken): Bool`: Whether `cancel(token)` was called. Examples: `std-parallel-cancel`.
- `async fun map<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>`: `f` applied to every element of `xs`, on the pool's workers; the results in the order of `xs`. Fails with the error of the smallest index that failed, after the chunks already running end; chunks not started do not run. Every element and every result crosses between workers, so they are immutable values (numbers, strings, records). Examples: `std-parallel-immutable-results`, `std-parallel-map`.
- `fun mapBlocking<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>`: `map` that does not await: for code with no scheduler, such as top-level code. Examples: `std-parallel-map-blocking`.
- `async fun mapResults<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<Result<R, Error>>`: Every element's outcome, `Ok(value)` or `Err(error)`, in the order of `xs`: no failure stops the others. Examples: `std-parallel-map-results`.
- `fun mapResultsBlocking<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<Result<R, Error>>`: `mapResults` that does not await.
- `async fun forEach<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null)`: `f` called on every element of `xs` on the pool's workers, for what it does there: its results are dropped. Examples: `std-parallel-for-each`.
- `fun forEachBlocking<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null)`: `forEach` that does not await.
- `async fun range<R>(n: Int, f: worker fun(Int): R, from: Int = 0, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>`: `f(i)` for every index from `from` (0 unless given) up to `n`, excluded; the results in index order. Examples: `std-parallel-range`, `std-parallel-for-each`.
- `fun rangeBlocking<R>(n: Int, f: worker fun(Int): R, from: Int = 0, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>`: `range` that does not await.
- `async fun sum(n: Int, f: worker fun(Int): Int, from: Int = 0, on: Pool? = null, limit: Int = 0, chunk: Int = 0, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): Int`: The sum of `f(i)` for every index from `from` (0 unless given) up to `n`, excluded: Int, exact, whatever the chunks. Examples: `std-parallel-sum`.
- `fun sumBlocking(n: Int, f: worker fun(Int): Int, from: Int = 0, on: Pool? = null, limit: Int = 0, chunk: Int = 0, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): Int`: `sum` that does not await.
- `async fun all<R>(tasks: List<worker fun(): R>, on: Pool? = null, limit: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>`: Runs every task on the pool's workers and returns their results in the order of the list. Structured: no task outlives the call. When one fails, the tasks not started are not run, and the call fails, once the running ones end, with the error of the first task in the list that failed. Examples: `std-parallel-all`, `std-parallel-for-each`.
- `fun allBlocking<R>(tasks: List<worker fun(): R>, on: Pool? = null, limit: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>`: `all` that does not await.
- `async fun allResults<R>(tasks: List<worker fun(): R>, on: Pool? = null, limit: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<Result<R, Error>>`: Every task's outcome, `Ok(value)` or `Err(error)`, in the order of the list: no failure stops the others. Examples: `std-parallel-all-results`.
- `fun allResultsBlocking<R>(tasks: List<worker fun(): R>, on: Pool? = null, limit: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<Result<R, Error>>`: `allResults` that does not await.

Include, as the examples write it: `include std.parallel as parallel`.

## Example

Example `std-parallel-map-blocking` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-parallel-map-blocking): Run a parallel map from top-level code. Its output is checked by `verify`.

```froglet
include std.parallel as parallel

fun cube(n: Int): Int {
    return n * n * n
}

var cubes = parallel.mapBlocking([1, 2, 3, 4, 5], cube)
```

driver.flet, appended after the solution by the grader:

```froglet
print(cubes)
```

Output of the driver:

```text
[1, 8, 27, 64, 125]
```

Other examples that include it: `std-parallel-sum`, `std-parallel-range`, `std-parallel-immutable-results`, `std-parallel-all`, `std-parallel-map`, `std-parallel-cancel`, `std-parallel-map-results`, `std-parallel-pool`, `std-parallel-all-results`, `std-parallel-for-each`.
