# std.workers

Source: Bundled/std.workers/project.pad. The Affinity a worker asks for, and bands, which splits a range of indices between workers. Modules: `std.workers`. Tiers: vm, il.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.workers/workers.flet (exported declarations):

- `enum Affinity { Any, Performance, Efficiency, Core(Int) }`: Where a worker's thread runs. Performance and Efficiency are tiers the operating system honours as it can (on macOS a QoS class, which Apple silicon maps to its performance or efficiency cores); Core(n) pins the thread to core n where the kernel allows it (Linux, Windows) and is refused on macOS, which offers no way to pin a thread. Examples: `std-workers-affinity`.
- `record Band { start: Int, end: Int }`: One part of a range of indices split between workers: from start, included, to end, excluded. Examples: `std-workers-bands`.
- `fun bands(count: Int, parts: Int): List<Band>`: Splits the indices 0 to count - 1 into at most `parts` bands of near-equal size, in order, the first bands taking one index more when the division leaves a remainder. No band is empty. Examples: `std-workers-bands`.

Include, as the examples write it: `import std.workers.{ Affinity }`, `import std.workers.{ Band, bands }`.

## Example

Example `std-workers-affinity` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-workers-affinity): Ask for a worker to run on a performance core. Its output is checked by `verify`.

```froglet
import std.workers.{ Affinity }

fun render(frames: Int): Int {
    return frames * 16
}

fun renderOnFastCore(frames: Int): Int {
    var worker = Worker.spawn(render, frames, affinity: Affinity.Performance)
    return await worker.join()
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    print(await renderOnFastCore(60))
}
check().detach()
```

Output of the driver:

```text
960
```

Other examples that include it: `std-workers-bands`.
