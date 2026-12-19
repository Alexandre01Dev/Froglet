# std.parallel

Data-parallel loops on a pool of workers: `map`, `forEach`, `range`, `sum` and `all`. Each call cuts its work into
chunks, hands them to the pool's workers one at a time (a worker that finishes early takes the next), and gives the
results back in the order of the input. Written in Froglet over the built-in `Worker` and `WorkerChannel`
(FROGLET_SPEC.md §10.6.1).

Use `parallel = off` in the project block (`parallel off` in line manifests) to run these calls sequentially.
The compiler makes `cpuCount()` report one for this project, even with a larger `FROGLET_THREADS` setting.
Omit it or set `parallel = on` to use the normal environment and CPU count. Explicit workers remain available.

```froglet
include std.parallel as parallel;

fun square(n: Int): Int { return n * n; }

fun main() {
    print(await parallel.map([1, 2, 3, 4], square));                         // [1, 4, 9, 16]
    print(await parallel.sum(1000, fun(i: Int): Int { return i; }));        // 499500
    print(await parallel.range(4, fun(i: Int): Int { return i * 10; }));    // [0, 10, 20, 30]
    print(await parallel.all([fun(): Int { return 1; }, fun(): Int { return 2; }]));  // [1, 2]
}
main().detach();
```

Every call has a form that does not await, for code with no scheduler: `mapBlocking`, `forEachBlocking`,
`rangeBlocking`, `sumBlocking`, `allBlocking`, `mapResultsBlocking`, `allResultsBlocking`.

## What the functions take

The function is a `worker fun` parameter: it runs on another worker, so the compiler accepts, where the call is
written, a function declared at module scope, or a lambda written in the call that captures only consts holding
immutable values (FLET1981, FLET1982). The statics it reaches must be consts too (FLET1983). The elements and the
results cross between workers by copy, so they are immutable values: numbers, strings, records, enums,
`PersistentList`, `PersistentMap`. A mutable `List` as a result fails the call with FLET2040. The function is
synchronous: it cannot `await`. Each chunk carries its own elements, so a worker receives only the elements it
works on and the input of `map` or `forEach` is copied once in all, not once per worker.

| Function | Gives |
|---|---|
| `map(xs, f)` | `List<R>`: `f(x)` for every element, in the order of `xs` |
| `mapResults(xs, f)` | `List<Result<R, Error>>`: every outcome, no failure stops the others |
| `forEach(xs, f)` | nothing: `f` runs for what it does |
| `range(n, f, from: 0)` | `List<R>`: `f(i)` for `i` from `from` up to `n`, excluded |
| `sum(n, f, from: 0)` | `Int`: the exact sum of `f(i)` over the same indices |
| `all(tasks)` | `List<R>`: each `fun(): R` of the list run, results in its order |
| `allResults(tasks)` | `List<Result<R, Error>>` |

Ranges are not values in Froglet, so `range` and `sum` take a count and `from:`.

## Options

Every call takes these named arguments:

| Option | Default | Does |
|---|---|---|
| `on: Pool` | the shared pool | the pool to run on |
| `limit: Int` | 0: the whole pool | at most this many workers for this call |
| `chunk: Int` | 0: about 4 chunks per worker | elements per chunk |
| `order: Order` | `Order.Input` | `Order.Completion`: results in the order the chunks finished |
| `timeout: Duration` | none | stops between two elements once it is up; the call fails with `Timeout` |
| `cancel: CancelToken` | none | `parallel.cancel(token)` stops the call between two elements; it fails with `Cancelled` |
| `sequential: Bool` | `null`: in sequence below 256 elements | `true` always in sequence, `false` always on the pool |

On failure the call raises the error of the smallest index that failed, once the chunks already running end; the
chunks not started do not run. `mapResults` and `allResults` collect every outcome instead.

## Pools

```froglet
const io = parallel.pool(4);           // a dedicated pool of 4 workers, started on its first call
parallel.threads(2);                   // the shared pool has 2 workers from its next call on
parallel.shutdown(io);                 // stops its workers; the next call starts them again
```

The shared pool has `cpuCount()` workers, started on first use and reused by every call. Pool workers end on their
own once the whole program waits with nothing left to do (`WorkerChannel(closeWhenIdle: true)`), so a program never
has to stop them.

A pool runs one call at a time. A call that finds its pool busy runs in sequence where it is: a call made from inside
a pool worker therefore never starts more threads than the pool has.

`FROGLET_THREADS=1` in the environment makes `cpuCount()` 1, and every call runs in sequence: the output stays the
same, which makes a parallel program easy to debug (a call in sequence crosses nothing, so it also accepts a mutable
result that the pool would refuse). Any other number sizes the shared pool.

## The `pool` syntax

The package also ships a syntax, on in every project unless `project.pad` says `syntax.deny = [std.parallel]`:

```froglet
fun report(paths: List<String>) {
    pool for (path in paths) {              // forEachBlocking: waits here; awaits in an async function
        compress(path)
    }
    pool(4, chunk: 16) for (y in 0..height) { renderRow(y) }   // rangeBlocking, on a pool of 4 workers
    pool together {                         // allBlocking: each statement is a task
        var low = countPrimes(0, 50000)
        var high = countPrimes(50000, 100000)
    }
    print(low + high);                      // the vars are there once the block ends
}

async fun squares(xs: List<Int>): List<Int> {
    return await pool for (x in xs) { x * x };   // as an expression: a Future of the values
}
```

The body runs on another worker: it reads consts and its own values and never changes a variable outside
(FLET1982, reported at the body). The first failure is raised at the end of the construct. `pool(x)` with no `for` or
`together` after it is a call, so a function or variable named `pool` keeps working. `pool for await` is refused:
`for await` reads a stream one value at a time. `lower.flet` is the lowering, written in Froglet;
`FROGLET_SPEC.md` §10.6.1 has the table of what each form becomes.

## Examples to run

`Examples/Froglet/workers/README.md` has an example and the exact command for each part: the syntax policy, the
functions and their options, `FROGLET_THREADS=1`, the `pool` syntax and what `syntax.deny` does, and
`Future.all` / `Future.any`, with the output of each run.

## Not here

- `chunks(move buffer, rows, f)`, which would hand bands of a mutable buffer to the workers and back, is not written:
  `Worker.spawn` with `move` and `bands` from std.workers does it (`Examples/Froglet/workers/noise.flet`).
- Native `map` supports typed lists of Int, Float and Bool, including typed results. A list stored as a sequence
  of numeric records or narrower numbers still needs a supported representation (FLETC1510).
