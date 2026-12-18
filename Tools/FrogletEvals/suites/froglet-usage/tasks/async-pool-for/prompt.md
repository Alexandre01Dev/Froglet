# Run a loop's iterations on a pool of workers

`pool for (x in xs) { expression }` runs each iteration on another worker; as an expression it is a Future of the values, in order, so `await` it inside an async function; its values come back as a `List<Any>`, so declare that (`List<Int>` is refused, FLET1217). The body may read consts and its own values only.

Output:
```text
[1, 4, 9, 16, 144]
```

Not: `var values = pool for (x in xs) { x * x }` — prints `<future>` instead of `[1, 4, 9, 16, 144]`.

Keywords: pool for, parallel for, Parallel.For, parallel loop, rayon par_iter, OpenMP parallel for, workers, std.parallel
