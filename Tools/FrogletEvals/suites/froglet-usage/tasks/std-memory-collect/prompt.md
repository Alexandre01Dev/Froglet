# Collect garbage at a loading screen or at the end of a frame

`memory.collect()` collects now and returns how many cells it freed; `memory.collectFor(microseconds)` collects for a bounded time and returns how many candidates still wait. Natively they count; on the virtual machine .NET collects by itself and both answer 0, which does not mean nothing was garbage.

Signatures:
```froglet
module std.memory
export fun collect(): Int
export fun collectFor(microseconds: Int): Int
```

Output:
```text
freed 0 cells, 0 still waiting
```

Not: `var freed = memory.bytes()` — prints the bytes the program holds (a large number that changes from run to run) instead of `freed 0 cells, 0 still waiting`.

Keywords: gc, garbage collection, collect, System.gc, GC.Collect, gc.collect, frame budget, std.memory
