# Froglet and the Tracy profiler

## Use the CLI written in Froglet

Run `frog diagnose main.flet` to measure a native program without Tracy. To see the same calls in Tracy, install `canon.tracy-profiler` and select it with `--profiler tracy`. The program needs no import or manual zone. See [native profiling](profiling.md) for a complete example and [the library](../../Packages/canon/tracy-profiler/README.md) for build instructions.

The [earlier adapter](optional-packages.md) remains available for projects with manual zones and an explicit `FROG_DIAGNOSE_TOOL`.

## Archived C# driver

The remaining sections describe the previous C backend and its measurements at `aa94f6bcfba4`. Its automatic downloads, `frog run --tracy` flags and automatic instrumentation are specific to that driver. The trace format reference remains useful for the separate converter.

A native Froglet program can be built so that [Tracy](https://github.com/wolfpld/tracy) sees inside it: every
Froglet function is a zone with its Froglet name, file and line, and the program's allocations, messages, plots and
frames are on the same timeline. Two ways to use it:

- **`frog diagnose game.flet`** — the diagnosis session. One command builds the program instrumented, runs it while
  Tracy's own capture tool records it without a screen, and writes one report folder: the capture for Tracy's
  viewer, and the black box report (`resume.md`, `trace.json`, `logs.txt`) for Scalpel and `frog trace`.
- **`frog run game.flet --native --tracy`** — the same build, run by itself, for Tracy's viewer to connect to live.

Both are the native target (the C backend). The VM, the IL tier and the web build are not instrumented (see
[What is not covered](#what-is-not-covered)).

> **A profiling build, never one that ships.** Tracy's protocol has no authentication: whatever connects to the
> program's port can read its memory. The client frog builds listens on 127.0.0.1 only and does not announce itself
> on the network, but every local process can still connect.

## The diagnosis session: `frog diagnose`

```
frog diagnose [file.flet] [--output <folder>] [--stack-depth <n>] [--seconds <n>] [--entry <function>] [-- args…]
```

Without a file, the project's startup file, as `frog run`. The program runs as `frog run --native` runs it: its
top-level code, then `main` (or `--entry`). What it prints is shown as it runs.

It writes a folder (by default a new one where the engine writes its black box reports, so `frog trace` finds it;
`--output` names another):

| File | What it is | Read it with |
|---|---|---|
| `capture.tracy` | the whole run, as Tracy recorded it | Tracy's viewer, **release 0.14.1** |
| `trace.json` | the same run as Chrome trace events, the black box's format | Scalpel, https://ui.perfetto.dev |
| `resume.md` | how the run ended, where the time went, memory, frames, the last lines printed | `frog trace <program>`, any editor |
| `logs.txt` | every line the program wrote, standard output and error | any editor |
| `.frog-trace-report` | the marker that makes the folder a black box report | — |

Options:

- `--stack-depth <n>`: how many frames of call stack each allocation and free carries, 0 to 62. Default 16; 0 sends
  none, which is the cheapest (see [What it costs](#what-it-costs)).
- `--seconds <n>`: stop after n seconds, for a program that never ends by itself. The program is stopped once the
  capture is saved.
- Ctrl+C stops the program; the capture and the report are still written.
- `frog diagnose` exits with the program's exit code (2 for a Froglet runtime error), so the report of a failed run
  is written too, with the reason `diagnosis: exit code 2`.

The first use builds what the session needs, and keeps it in frog's cache (`~/.frog/cache/tracy/v0.14.1`):

1. Tracy's source, fetched with git from its official repository at the tag `v0.14.1` and checked against the
   commit that tag names (`30997d5c…`, the one FrogEngine's `FROG_TRACY` pins). Tracy is under the 3-clause BSD
   license; frog does not ship it.
2. Tracy's client, compiled once (a few seconds) and linked into every instrumented program.
3. Tracy's `tracy-capture`, and frog's own `frog-tracy-export` (the source is `Tools/TracyExport`), built with
   cmake: a few minutes, once. cmake downloads the libraries Tracy's own build asks for (capstone, zstd, ppqsort).

It needs git, cmake, a C compiler and a C++20 compiler. To work without the network, or with pieces built
elsewhere:

| Variable | Names |
|---|---|
| `FROG_TRACY_DIR` | a checkout of Tracy at v0.14.1 (checked: another release is refused) |
| `FROG_TRACY_CAPTURE` | a `tracy-capture` of that release |
| `FROG_TRACY_EXPORT` | a `frog-tracy-export` |

## Live: `frog run --native --tracy`

```
frog run game.flet --native --tracy [--tracy-wait] [--stack-depth <n>]
```

Start Tracy's viewer (release 0.14.1) on the same machine and connect to `127.0.0.1` (port 8086, or `TRACY_PORT`).
The program records from its first instruction whether or not a viewer is connected, and keeps what it recorded in
memory until one reads it: a long run with nobody connected grows. `--tracy-wait` keeps the program alive at its
end until a viewer has read everything, which a short program needs (it is over before anyone connects).

The viewer on another machine: the client accepts connections from its own machine only. Forward the port
(`ssh -L 8086:127.0.0.1:8086 <machine>`) and connect the viewer to 127.0.0.1.

## What Tracy receives

| | From | In Tracy |
|---|---|---|
| Zones | every Froglet function, the top-level code (`<top level>`), every `fun() { … }` block (`$lambda:n`) | a zone with the function's name, the Froglet file and the line of its declaration |
| Named zones | `trace.measure("phase", fun() { … })` | a zone named `phase` (function `trace.measure`) |
| Messages | `trace.mark(name)`, `trace.mark(name, detail)` | a message, `name` or `name: detail` |
| | each line the program prints (Linux with glibc only) | a message |
| Plots | `trace.plot("enemies", count)` | a plot of that name |
| Frames | `trace.frame()`, `trace.frame("physics")` | the main frame set, or one of that name |
| Memory | every allocation and free of the program and of Froglet's runtime | memory events, with a call stack (`--stack-depth`) |
| The collector | each run of the cycle collector | a zone `collect cycles`, and a plot `froglet cycle roots` |
| Threads | the main thread | `Main thread` (Tracy names it itself) |
| Source | the Froglet files of the zones | the capture carries them: the viewer shows Froglet code |

The call stacks of memory events are native frames, as Tracy collects them. Their functions have the C backend's
names (`flet_spawn_1` is `spawn`), and their lines are **Froglet lines**: an instrumented unit maps each statement's
C to its Froglet file and line (`#line`), so the viewer opens the Froglet source at the allocating statement.

What a native Froglet program does not have, and so does not send:

- **Other threads, tasks and locks.** The native runtime has no worker threads, no `async` and no locks yet (the C
  backend refuses `std.workers` with `FLETC1530`). There is one thread, which Tracy names, and no lock to contend on. The
  export already writes lock waits (below), so a program whose native libraries announce locks to the same Tracy
  client gets them.
- **Sampling and context switches.** Tracy collects them where the system allows it (root on Linux, an elevated
  viewer on Windows); a plain user's run has zones only.
- **Blocks of a mimalloc build.** The runtime allocates through its world (`froglet_mem_alloc`, `froglet_mem_calloc`,
  `froglet_mem_realloc`, `froglet_mem_free`, Docs/froglet/memory.md). With the default, the C library's allocator,
  those call `malloc`, `calloc`, `realloc` and `free`, which an instrumented build routes through wrappers: every
  block is seen — except a cell taken back from the runtime's own free lists, which is reused without a new event
  (Tracy shows the block as one long allocation). Under `allocator = auto` a Tracy build is on `malloc`, on Windows
  too. A build on mimalloc (`allocator = mimalloc`, `--malloc mimalloc`) allocates from the world's `mi_heap` instead,
  which nothing announces yet: the place is `froglet_mem_raw_alloc`, `froglet_mem_free`
  and `froglet_mem_realloc`, with the two macros `froglet-tracy.h` already defines, `FROGLET_TRACY_ALLOC(pointer,
  size)` and `FROGLET_TRACY_FREE(pointer)` (and `mi_heap_destroy` at a world's close frees without telling). The
  world's trim and `heap_committed_bytes` would be natural plots.

## In the language: `std.trace`

```flet
include std.trace as trace;

fun update(world: World) {
    trace.measure("physics", fun() {          // a named zone around a block
        step(world);
    });
    trace.plot("bodies", world.bodies.length); // a number over time (an Int or a Float)
    trace.mark("wave", "12 enemies");          // a message
    trace.frame();                             // a frame ends here
}
```

`std.trace` is the black box's module (FROGLET_SPEC.md §13.6): the same calls reach the engine's black box when the
program runs in the engine, the browser's performance timeline on the web, and Tracy in an instrumented native
program. A program needs none of them to be diagnosed: every function is a zone already.

The compiler switch is `--tracy` on `frog run --native`, and it is always on in `frog diagnose`. In the compiler it
is `FletCCompiler.InstrumentFunctions`. There is no attribute to instrument one function: the switch instruments all
of them, and `trace.measure` names what a function boundary does not show.

## What it costs

**Off: nothing.** Without the switch the C backend emits no zone and no profiler header, and the instrumented unit
with its instrumentation lines removed is the uninstrumented unit, byte for byte
(`TracyInstrumentationTests.On_TheSwitchOnlyAddsLines`): the C compiler is given the same code as if the switch did
not exist. Checked on the machine code too: with the switch off, `froglet-rt.c` and a program compile (clang -O2) to
the same instructions as with `main`'s runtime. What `std.trace` emits for a profiler is under `#ifdef FROGLET_TRACY`, which only an instrumented build
defines; in a native program on its own, `trace.*` calls compile to functions that do nothing.

**On**, measured with `scripts/tracy-overhead.sh` on `Examples/Froglet/tracy/overhead.flet` (2.69 million calls of
`fib`, 100,000 lists of 8 records, a loop of 200 million iterations that calls nothing), clang -O2, x86-64 Linux, best
of five runs, on a machine other jobs were using (two runs of the script, 40 minutes apart, are given where they
differ):

| Build | Wall time | |
|---|---:|---|
| off (`frog run --native`) | 0.16 to 0.17 s | |
| on, nothing connected, call stacks off | 0.59 to 0.61 s | |
| on, nothing connected, call stacks 16 deep | 0.88 to 0.92 s | |
| on, captured by `tracy-capture` (to the end of the send) | 0.77 to 0.82 s | a 7.2 MB capture |

- **About 0.4 s per run is Tracy itself starting** (it calibrates its timer): an empty program takes 0.001 s off
  and 0.40 to 0.41 s on. It is paid once, whatever the program does.
- **10 to 14 ns per zone** once that start is left out, memory events without call stacks included. A function
  that only calls, like `fib`, is the worst case: it does nothing else. A loop that calls nothing costs nothing.
- **Call stacks** are the expensive part of memory events: 16 frames on each allocation and free added about
  0.3 s here. `--stack-depth 0` turns them off.
- **Memory**: the client buffers events until something reads them (a few tens of bytes per zone). Under
  `frog diagnose` the capture tool reads as the program runs.
- **Size**: the instrumented binary carries Tracy's client and debug information: 2.1 MB against 35 KB here.

Function zones change what the C compiler can inline, so an instrumented program's timings are not the release
build's: use them to find where the time goes, not to state how fast the program is.

## The `trace.json` of a diagnosis

`trace.json` is the format FrogEngine's black box writes (`engine_trace.cpp`, described in the engine's
`BLACKBOX.md`): Chrome trace events, one event per line, with additions that a reader of the engine's files can
ignore. It is the shape Scalpel's reader takes for a Tracy capture (agreed with the `scalpel-reports` session, whose
reader and its limits came first). Times are microseconds from the start of the capture, with three decimals. `pid`
is 1.

```json
{"displayTimeUnit":"ms",
 "otherData":{"reason":"diagnosis","source":"tracy","tracyVersion":"0.14.1","app":"program","captureName":"…",
              "captured":"1796310701","host":"…","firstUs":0,"lastUs":218260,"events":19104,
              "zones":"18807","zones.dropped":"0","memory.dropped":"0","plots.dropped":"0",
              "messages.dropped":"0","frames.dropped":"0","locks.dropped":"0"},
 "traceEvents":[ … ],
 "stackFrames":{ … },
 "memory":[ … ],
 "summary":{ … }}
```

`otherData`: `source` is `"tracy"` (what tells a reader the file is a Tracy capture); `reason` is `diagnosis`, or
`diagnosis: exit code <n>`; `app` is the captured program's name, `captureName` the capture's, `tracyVersion` the
release. `firstUs` and `lastUs` (numbers) are the span the file covers, and `events` (a number) how many events that
span has before the bounds below. `zones` is the number of zones in the whole capture; each `<kind>.dropped` says how
many events of that kind the span has that are not in the file. Those, `captured` (seconds since 1970) and `host` are
strings, as the engine's metas are.

### `traceEvents`

| Event | `ph` | Fields |
|---|---|---|
| Process and thread names | `M` | as the engine: `name` `process_name` or `thread_name`, `tid`, `args.name` |
| Zone | `X` | `tid`, `ts`, `dur`, `cat`, `name`, `args.file`, `args.line`; `args.function` when the zone's name is not its function's; `args.text` when the zone has a text |
| Frame | `X` | `cat` `frame`, `name` `frame` (the main set) or the set's name, `tid` 0, `ts`, `dur` |
| Plot | `C` | `name`, `ts`, `args.value`, `tid` 0 |
| Memory in use | `C` | `name` `memory.default` (or `memory.<pool>` for a named pool), `args.value` the bytes allocated and not freed, `tid` 0 |
| Message | `i` (`s` `t`) | `cat` `log`, `name` (the first line, 80 bytes), `tid`, `ts`, `args.level` (`debug`, `info`, `warn`, `error`), `args.text` |
| Lock waited for | `X` | `cat` `lock-wait`, `name` the lock's, the waiting thread's `tid`, `ts`, `dur`, `args.file`, `args.line`, `args.lock` (Tracy's lock id) |
| Lock held | `X` | `cat` `lock-hold`, the same fields, on the holding thread |
| Allocation, free | `i` (`s` `t`) | `cat` `memory`, `name` `alloc` or `free`, `tid`, `ts`, `args.ptr` (`"0x…"`), `args.bytes`, `args.pool` for a named pool, and `sf` when it has a call stack |

A zone's `cat` says what it is:

| `cat` | Zone |
|---|---|
| `froglet` | a Froglet function: `args.file` is a `.flet` file, `args.line` the line of its declaration |
| `measure` | a `trace.measure`: `name` is the measure's name, `args.function` is `trace.measure`, `args.line` is the call line when available |
| `runtime` | Froglet's runtime (`collect cycles`) |
| `zone` | anything else a Tracy client sent (a native library's own zones) |

A free's `args.bytes` is the size of the block it frees. Messages are the black box's log lines: a `trace.mark` and
a printed line are both `info`. Frames have no thread in Tracy, hence `tid` 0; a program that calls no
`trace.frame` has no frame event. A frame ends at each `trace.frame()`: 40 calls are 40 frames, the first from the
program's start. (Tracy's viewer shows two more: its own start before the program, and what follows the last mark.) A lock wait is from the moment a thread asked for the lock to the moment it got
it; a hold from then to its release.

### `stackFrames`

The Chrome format's own table of call stacks, as a tree: an allocation's or a free's `sf` is the id of its innermost
frame, and each frame names its caller.

```json
"stackFrames":{"1":{"name":"main","category":"/usr/src/libc-start.c:58"},
               "2":{"name":"flet_main_4","category":"/work/game.flet:41","parent":"1"},
               "3":{"name":"flet_labels_3","category":"/work/game.flet:35","parent":"2"}}
```

`name` is the function (a C name: `flet_<function>_<n>` for a Froglet function), `category` is `file:line` — a
Froglet file and line for Froglet code — or empty when Tracy could not resolve it. A frame without `parent` is the
outermost.

### `memory`

The places that still hold memory at the end, the largest first, 500 at most:

```json
"memory":[{"zone":"labels","file":"/work/game.flet","line":35,"bytes":4096,"count":50,"grew":4096}]
```

A place is the innermost frame of the allocation's call stack that is Froglet code: `zone` is the Froglet function,
`file` and `line` the statement. Without Froglet code on the stack it is the first frame Tracy resolved, and without
a call stack (`--stack-depth 0`) `zone` is `(no call stack)`. `bytes` and `count` are what the place holds at the
end; `grew` is `bytes` less what it held at the start (of the window, when one is asked for).

### `summary`

Computed over the whole capture, whatever the window and the bounds.

| Field | |
|---|---|
| `duration_us` | the capture's length |
| `zone_count`, `message_count`, `lock_wait_count` | totals |
| `zones` | the 50 source locations with the most time of their own: `cat`, `name`, `file`, `line`, `count`, `total_us`, `self_us` (the calls they make left out), `max_us` |
| `memory` | `allocs`, `frees`, `bytes_allocated`, `peak_bytes`, `not_freed_count`, `not_freed_bytes` |
| `frames` | per frame set: `name`, `count`, `median_us`, `p95_us`, `max_us` |
| `sources` | the source files the capture carries |

### Bounds, and the converter by itself

A capture of an instrumented program can hold tens of millions of zones; a reader has limits (Scalpel's: 200,000
events and 32 MiB a file). The export never writes more than 150,000 events nor more than 24 MiB, and says in
`otherData` what it left out; `summary` counts everything and `capture.tracy` has every event.

| Kind | Kept when there are too many |
|---|---|
| Zones | the longest, as many as the events and the bytes left by the other kinds allow |
| Frames | the longest, a fifth of the events at most |
| Plots | every k-th point of each plot, a fifth of the events at most |
| Messages | the first, a fifth at most |
| Lock waits and holds | the longest, a tenth at most |
| Memory in use | every k-th change and the last, a tenth at most |
| Allocations and frees | those of the largest blocks, a tenth at most |

`frog-tracy-export` is the converter, and works on any capture of Tracy 0.14.1 (and older, down to 0.11), a
FrogEngine one included:

```
frog-tracy-export <capture.tracy> [<trace.json>] [--from <µs>] [--to <µs>] [--min-dur <µs>]
                  [--max-events <n>] [--max-bytes <n>] [--max-memory <n>] [--reason <text>]
```

Without an output file the JSON goes to standard output: that is how Scalpel runs it to open a `.tracy` file
(`SCALPEL_TRACY_EXPORT=<path to frog-tracy-export>`), asking again with `--from` and `--to` for the window shown at
each zoom. `--min-dur` leaves out shorter zones; `--max-memory 0` writes no allocation one by one. On failure it
exits with a code other than 0 and says why on the first line of standard error (a capture of a newer Tracy is
refused with both versions).

### The converter in a page or under node (WebAssembly)

The same source builds with emscripten into `frog-tracy-export.js` (79 KB) and `frog-tracy-export.wasm` (900 KB),
for a reader that cannot start a process, such as Scalpel's site:

```
source <emsdk>/emsdk_env.sh
emcmake cmake -S Tools/TracyExport -B <build> -G Ninja -DCMAKE_BUILD_TYPE=Release -DNO_ISA_EXTENSIONS=ON -DTRACY_DIR=<tracy v0.14.1>
cmake --build <build>
```

The script defines `createFrogTracyExport`, a module factory. The capture's bytes go into the module's own file
system, the converter is called with the command line above, and the JSON is read back:

```js
const module = await createFrogTracyExport({ printErr: line => errors.push(line) });
module.FS.writeFile("/capture.tracy", bytes);                      // a Uint8Array
const code = module.callMain(["/capture.tracy", "/trace.json", "--max-events", "150000"]);
const json = code === 0 ? module.FS.readFile("/trace.json", { encoding: "utf8" }) : null;   // else errors[0] says why
```

One module answers as many calls as wanted (a new window with `--from` and `--to` at each zoom); a file that is not
a capture, or one of a newer Tracy, is answered with a code other than 0 and the same first line of error as the
native converter. On the sample's capture the output is the native converter's, byte for byte
(`node scripts/tracy-export-wasm-check.mjs <frog-tracy-export.js> <capture.tracy> [<expected trace.json>]`).

- **Threads.** Tracy's reader decompresses on threads, so the module is built with them (a pool of four workers):
  a browser gives it `SharedArrayBuffer` only on a cross-origin isolated page (`Cross-Origin-Opener-Policy:
  same-origin` and `Cross-Origin-Embedder-Policy: require-corp`), and `callMain` blocks, so it is called from a
  worker, not from the page's main thread. Tracy's own web viewer has the same two requirements.
- **Memory.** 128 MB at start, growing as needed up to WebAssembly's 4 GB; Tracy's reader holds the whole capture
  in memory, so a capture that needs more cannot be read in a page (the native converter can). The sample's 357 KB
  capture took node's process from 100 MB to 215 MB.
- **Engines.** The module uses WebAssembly's exceptions and threads: node 22 and the current browsers.
- Checked under node 22 only; no browser was run.

## What is not covered

- **The web target.** A page has no Tracy client (and must not have one: the protocol is an open door). On the web
  `std.trace` goes to the browser's performance timeline, which the browser's own profiler shows.
- **The VM and the IL tier.** `frog diagnose` refuses `--vm` and `--il`. A program the C backend cannot compile yet
  cannot be diagnosed this way; frog says which construct stopped it.
- **Libraries (`frog build --lib`).** A page script runs inside the engine, whose black box already gives
  `trace.measure` and `trace.mark` to Tracy when the engine is built with `FROG_TRACY`. Per-function zones in a
  library are not built yet; `trace.plot` and `trace.frame` do nothing in a library until the page host has
  operations for them (c-abi.md).
- **Windows and macOS** are written for (link flags, no tee of standard output there) but were only run on Linux.
- **Named measures** open at the call to `trace.measure`, even when the closure begins on the next line.
  A measure with no source location keeps the program file and line 0.
- **Printed lines as messages** need glibc (`fopencookie`); elsewhere they are in `logs.txt` only.

## Checking it

- `dotnet test Tests/Froglet.Tests --filter "FullyQualifiedName~Tracy"`: the compiler switch, the instrumented
  program against a stand-in for Tracy's header (under the sanitizers), the report folder. Needs a C compiler only.
- `scripts/tracy-check.sh <frog>`: the real thing — `frog diagnose` on `Examples/Froglet/tracy/diagnose.flet`, then
  the capture's export checked for the zones' Froglet names and lines, measures, frames, plot, messages and memory
  events. Needs Tracy (fetched or `FROG_TRACY_DIR`), no screen.
- `scripts/tracy-overhead.sh <frog> <tracy-capture>`: the numbers above.
- `node scripts/tracy-export-wasm-check.mjs …`: the WebAssembly converter against the native one, on a capture.

In Tracy's viewer, which needs a screen, look at: the zones of `capture.tracy` named as the Froglet functions, a
click on one opening the Froglet source at its line; the `simulate` and `think` zones; the `farthest` plot; the
frame bar (40 marks); the messages; the memory tab, with an allocation's call stack opening a Froglet line.
