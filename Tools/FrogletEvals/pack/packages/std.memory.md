# std.memory

Source: Bundled/std.memory/project.pad. Collect cycles now or for a bounded time, the bytes a program holds, and its memory pressure. Modules: `std.memory`.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Memory/StandardMemoryModule.cs (Froglet.StandardLibrary.Memory.StandardMemoryModule: the Froglet text it generates, exported declarations):

- `fun collect(): Int`: Collects now the cycles the program no longer reaches, and returns how many cells that freed. Natively, the cycle collector's count; on the virtual machine and typed IL, where .NET reclaims memory on its own, 0 after asking it to. A program must not read 0 as "nothing was garbage". After a level of 100 two-room cycles (Examples/Froglet/memory.flet), `Int freed = memory.collect();` is 200 natively, 0 on the VM. Examples: `std-memory-collect`.
- `fun collectFor(microseconds: Int): Int`: Collects for about `microseconds` at most — the end of a frame, an idle moment — and returns how many candidates are still waiting for the next call (0: none). 0 elsewhere than natively. At a frame's end: `Int waiting = memory.collectFor(2000);` (2 ms; 0 once everything was collected). Examples: `std-memory-collect`.
- `fun bytes(): Int`: The bytes the program holds now: natively its world's, on the virtual machine .NET's managed heap; -1 where it is not measured. Examples: `std-memory-pressure`.
- `fun underPressure(): Bool`: Whether the program's world crossed its pressure mark (80 % of its quota by default) since the last time this was asked: the moment to drop caches. Always false without a quota. `if (memory.underPressure()) { cache.clear(); }` Examples: `std-memory-pressure`.

Include, as the examples write it: `include std.memory as memory`.

## Example

Example `std-memory-collect` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-memory-collect): Collect garbage at a loading screen or at the end of a frame. Its output is checked by `verify`.

```froglet
include std.memory as memory

fun endOfLevel(): String {
    var freed = memory.collect()
    var waiting = memory.collectFor(2000)
    return "freed ${freed} cells, ${waiting} still waiting"
}
```

driver.flet, appended after the solution by the grader:

```froglet
print(endOfLevel())
```

Output of the driver:

```text
freed 0 cells, 0 still waiting
```

Other examples that include it: `std-memory-pressure`.
