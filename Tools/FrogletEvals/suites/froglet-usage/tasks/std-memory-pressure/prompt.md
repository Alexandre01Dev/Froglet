# Drop a cache when the program is under memory pressure

`memory.underPressure()` says, once per crossing, that the program passed its pressure mark (80 % of its quota): the moment to drop a cache. `memory.bytes()` is the bytes held now, or -1 where a backend cannot measure it; a fixed byte threshold of your own fires all the time on the virtual machine, whose .NET heap is already large.

Signatures:
```froglet
module std.memory
export fun bytes(): Int
export fun underPressure(): Bool
```

Output:
```text
3 true
```

Not: `if (memory.bytes() > 1000000) { cache.clear() }` — prints `0 true` instead of `3 true`.

Keywords: memory pressure, underPressure, bytes, heap size, cache eviction, onTrimMemory, low memory warning, std.memory
