# mimalloc, as the Froglet native runtime uses it

- **Version**: v3.7.2, released 2026-11-30 — tag `v3.7.2`, commit `d152301e379fd5040408a9a1f60b4b0db9811ab4`
  of <https://github.com/microsoft/mimalloc> (the official repository). Fetched on 2026-12-02 with
  `git clone --depth 1 --branch v3.7.2`.
- **Licence**: MIT, `LICENSE` beside this file. Copyright (c) 2018-2025 Microsoft Corporation, Daan Leijen.
- **What is kept**: `src/` and `include/` unchanged, without the upstream `readme.md` files and the Windows ETW
  manifest (`etw.man`, `etw-mimalloc.wprp`), which only an ETW trace session reads. Nothing is patched: an update
  replaces both folders and this file.

## How it is built

Never as a separate library, and only when asked for (`frog build --lib --malloc mimalloc`, `FROGLET_MIMALLOC=1 frog
run`, `FROGLET_BENCH_MALLOC=mimalloc` for the benchmarks): the default is the C library's `malloc`, which measured smaller
at rest on Linux and on Windows; mimalloc is faster on Windows, which the 1 MB rule of QUESTIONS-froglet-memory.md Q2 does not weigh (Docs/froglet/memory.md). A build that uses it compiles `src/static.c` — mimalloc's own single-file build — next to the runtime, with

```
-DFROGLET_MIMALLOC -DMI_BUILD_RELEASE -Dmi_decl_export= -I ThirdParty/mimalloc/include ThirdParty/mimalloc/src/static.c
```

`MI_BUILD_RELEASE` turns mimalloc's assertions off (without it, a build without `NDEBUG` is a debug build);
`mi_decl_export=` keeps its symbols out of a library's exports under `-fvisibility=hidden`. It does not replace
`malloc`: only the runtime's own allocations go to it, one heap per Froglet world (`Froglet/Native/froglet-rt-mem.h`).

Leaving `FROGLET_MIMALLOC` undefined (or `-DFROGLET_SYSTEM_MALLOC`) builds the runtime on the C library's `malloc`.

Why v3: its first-class heaps can be allocated from on any thread (`mimalloc.h`, "Heaps: first-class. Can allocate
from any thread"), which a library called by its host from more than one thread needs; v2's heaps belong to the
thread that made them.
