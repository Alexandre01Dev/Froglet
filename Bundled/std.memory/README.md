# std.memory

`std.memory` lets a program ask about the memory it runs in: collect the cycles it left behind, now or for a bounded
time (a frame's end, an idle moment), read how many bytes it holds, and learn when it has passed its memory pressure
mark. It works on every backend; where a backend cannot answer, it says so rather than giving a plausible zero.

## Use it

```flet
include std.memory as memory;
```

## Example

```flet
include std.memory as memory;

// A loading screen: collect everything the program no longer reaches.
Int freed = memory.collect();
print("collected now", freed);           // natively the cells freed; 0 on the virtual machine

// The end of a frame: collect for 2 ms at most; what is left waits for the next frame.
Int waiting = memory.collectFor(2000);

// Under a quota, the world says once that it passed its mark: the moment to drop a cache.
if (memory.underPressure()) {
    print("dropping the texture cache");
}

print("bytes held", memory.bytes());
```

Examples/Froglet/memory.flet in the Froglet repository is a complete version: it builds 100 two-room cycles, and
`collect()` frees their 200 cells natively.

## Functions

| Function | Answers |
|---|---|
| `collect(): Int` | collects now the cycles the program no longer reaches; returns how many cells that freed |
| `collectFor(microseconds: Int): Int` | collects for about that long at most; returns how many candidates still wait for the next call (0: none) |
| `bytes(): Int` | the bytes the program holds now; -1 where it is not measured |
| `underPressure(): Bool` | whether the program's world crossed its pressure mark (80 % of its quota by default) since the last time this was asked; always false without a quota |

## What each backend answers

| | `collect()` | `collectFor(us)` | `bytes()` | `underPressure()` |
|---|---|---|---|---|
| native (the C backend) | runs the cycle collector; the cells it freed | collects in slices; the candidates still waiting | the world's byte counter | true once after each crossing of the mark |
| virtual machine and typed IL | asks .NET's collector to run; 0 | 0 | .NET's managed heap | false |
| web build | 0 | 0 | -1 | false |

On the virtual machine and typed IL, .NET reclaims memory on its own, so `collect()` answers 0 there. A program must
not read 0 as "nothing was garbage".

Natively, the quota, the pressure mark and the collector's settings come from the host or the environment
(`FROGLET_MEMORY_QUOTA`, `FROGLET_MEMORY_PRESSURE`, `FROGLET_GC_THRESHOLD`, `FROGLET_GC_BUDGET_NS` and others).
Docs/froglet/memory.md describes worlds, the collector, the counters a host reads, and how to find a leak.

## Capabilities

None.

## Status

`std.memory` is the first, deliberately small part of the `Memory` namespace that FROGLET_SPEC.md §2.7 plans. Its
final shape is still open: until it is settled the figures are plain Ints, and -1 stands for a figure a backend
cannot measure.

The package keeps its native module, `nativememory`, internal: include `std.memory`, not `nativememory`.
