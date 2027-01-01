# FletVm inside another program

FletVm runs Froglet bytecode inside a program that is not Froglet: a page whose script is a `.fletbc`, a game's mods, a
plugin. That bytecode may be a stranger's. This page says what a host may ask of the machine for it, and what is left to
a program in the sandbox.

Three libraries, built by `Tools/FletVm/build-runners.sh <folder>` with the self-compiled frog:

| Library | Source | Runs |
|---|---|---|
| `libfletvm_dom` | `Tools/FletVm/PageDom.flet` | a page script (std.dom, [dom.md](dom.md)) |
| `libfletvm_page` | `Tools/FletVm/PageLogic.flet` | a page's logic without a document |
| `libfletvm_embed` | `Tools/FletVm/Embed.flet` | any functions, called one by one, with objects and lists held by handle: what [java.md](java.md) and [python.md](python.md) stand on |

The first is in each release of frog, in `fletvm` beside `bin`: the script leaves the commit it built from in `fletvm.commit`, and a
release takes no other than its own (`installer/native/package.py`).

Their C ABI is the one of `frog build --lib` ([c-abi.md](c-abi.md)). They hold no C beside it and read no file but the
one the host opens.

## What a call may spend

```c
fletvm_embed_limits(runtime, 2000000, 64 << 20);   /* steps, bytes; 0: no limit */
fletvm_embed_sandbox(runtime);
```

The three libraries export both. They hold for the modules that are open and for the next ones. A host that opens the
library through another one, which knows nothing of them, sets the environment before the runtime is made:

| Variable | Default | |
|---|---|---|
| `FLETVM_STEPS` | no limit | steps each call of the host may take |
| `FLETVM_MEMORY` | no limit | bytes the runtime may hold |
| `FLETVM_SANDBOX` | 0 | 1: nothing of the machine for the program |
| `FLETVM_NESTING` | 300 | how deep values and value methods may nest |

A value that is not a number (`FLETVM_MEMORY=64MB`) is FLETVM06 and no runtime is made: a limit that was meant must not
be missing in silence.

A call that passes a limit fails as a call that throws, with its code and the place it was at. The machine takes the
next call; the globals keep what the call had done to them.

| Code | |
|---|---|
| FLET5006 | past the steps |
| FLET5007 | past the memory, or a program whose tables alone would pass it (about 1000 bytes an instruction) |
| FLET5003 | calls, values or value methods nested too deep, with or without limits |
| FLET5005 | asked for what a sandbox does not give (`sleep`) |

**A step** is a turn of a loop or a call. What a native does over a long value counts too, one step for 64 elements or
characters. Nothing is counted between two steps, so a turn of more than 512 instructions, or a call that may run more
than 4096 before its next step, is charged for its length: no file can hide work between two steps. A call that waits for a
timer holds its host too: under a limit of steps, a second of waiting counts for ten million of them, what a loop takes in it.

**The program's own `catch`** takes such an error once a call, with a last 4096 steps and a sixteenth of the limit, or a
last megabyte, so that it can tell the host what happened, as a page's bridge does. The next time ends the call past
every `catch`: a loop around one ends too.

**Memory** is what the library's runtime holds, all modules together (`<lib>_memory_stats`, `bytes`). It is looked at
every 1024 steps and before a native makes a long value, so a call can pass the limit by what 1024 steps allocate. When
the runtime already holds more than the limit as a call begins, the call may work in what is there and not add to it.

**Depth.** Froglet's own calls live on lists of the machine: 100,000 of them, whatever the host's thread. What nests in
the machine's own code (a comparator that sorts, a `toString` in a `toString`, a value inside a value) takes the thread's
stack, about 1 KB a level: 300 levels hold on a thread of 512 KB, the least a Mac gives; a host with 8 MB may say
`FLETVM_NESTING=4000`.

## Where it failed

The bridge of [`frog embed`](embed.md) reads the place of an error it caught: `getAttribute("lf:place")` on any element is
answered by the machine, `12 hud.fletx`, or null outside a `catch` and for an error of a library of the language. An
`lf:call` that ends past every `catch` (FLET5003) is answered by the machine itself, `lf:throw` with the same place.

The message ends with the place, `(hud.fletx:12:5)`: file, line, column of the author's source, from the bytecode's debug
table. `libfletvm_dom` and `libfletvm_embed` also export `errorFile`, `errorLine` and `errorColumn` for the last failure:
`""` and 0 when it is not known. `frog build --bytecode` writes the table.

## What a program in the sandbox reaches

Bytecode has no `extern`, and no file, environment, process, network or random function exists in the machine, in a
sandbox or not: a name that is not in this list is refused when the file is opened.

| | Outside the sandbox | In it |
|---|---|---|
| computing: `Int`, `Float`, `String`, `range`, `min`, `max`, `clamp`, `nativemath.*`, `toUtf8`, `fromUtf8`, `str`, `typeOf`, `len`, `panic`, `assert`, the members of collections, `Future`, `Error`, std.json | yes | yes |
| `print` | the standard output (`console.log` in a page) | the host: `printed()` of `libfletvm_embed`, 64 KB kept; `console.log` in a page; the calls' `log` effects in `libfletvm_page` |
| `now()` | seconds since the runtime's first reading | the same, by the millisecond |
| `sleep` | yes | FLET5005 |
| std.dom, in `libfletvm_dom` | what the host answers | what the host answers: it is the host's to refuse |
| native tiers | none in these libraries | none |

The program still takes the host's time and memory, within the limits: set them with the sandbox.

**Native tiers.** The three libraries neither start a frog nor load native code, whatever `FLETVM_TIER` and `FLETVM_JIT`
say. In FletVm's own program (`Tools/FletVm/main.flet`) both are on by default, and a limit or the sandbox turns both off,
whatever the variables say. `FLETVM_TIER=off` alone still leaves the JIT (`FLETVM_JIT=off`), which is x86-64 only.

**A file no compiler writes** (cut short, wrong counts, jumps out of a function, operands of another type) is refused
when it is opened, or the call that meets it fails.

## Several at once

A library has one runtime a process ([c-abi.md](c-abi.md)). A **copy of the file under another name** gives a second one,
independent of the first: its globals, its limits, its failures, its thread. The functions keep their names, so the host
asks each copy for its own (`dlopen` then `dlsym` on that handle; do not link two of them).

```c
void *second = dlopen("libfletvm_dom_2.dylib", RTLD_NOW | RTLD_LOCAL);
int32_t (*create)(void **) = dlsym(second, "fletvm_dom_runtime_create");
```

Memory each copy adds to the process, measured on 23 December 2026 with `footprint` and `vmmap` (Mac, arm64), for
`libfletvm_dom` and a small page (70 KB of bytecode): 0.7 MB for an empty runtime (1.7 MB for the first of the process),
then 3.0 to 4.6 MB for the page, nearly all of it the tables the machine makes of its bytecode. All of that is dirty. Of
the library's 4.6 MB file, 2.8 MB are resident and clean, once a copy, and 0.2 MB dirty.

`libfletvm_embed` runs several modules in one runtime, which costs less, but they share the memory limit, and a thread at
a time.

What a library with several runtimes would take, not done: the code `frog build --lib` makes already takes its module as
a parameter and keeps its globals there, and a runtime's memory world opens and closes on its own; what is one a process
is the current module of `Tools/FletLlvm/runtime/fletllvm-lib.c`, its table of result types, the thread-local caches keyed
by module and the page a call answers to. Each export would set them as it begins and put them back as it ends, and
c-abi.md's "one runtime at a time" would change.

## What it costs

Measured on 23 December 2026 by `Tools/FletVm/bench/calls.sh` (Mac, arm64, shared with other work; the least processor
time of several rounds). A call is one from C into a small exported function, a turn is one of a loop of ten million:

| | A call | With the collector left to the host | Ten million turns |
|---|---|---|---|
| a library of `frog build --lib` | 17 ns | 17 ns | 9 ms |
| the same code in `libfletvm_embed` | 8.4 µs | 1.9 µs | 918 ms |
| the same, with both limits | 8.3 µs | 2.0 µs | 900 ms |
| an event of a page in `libfletvm_dom` | 273 µs | 2.6 µs | |
| LuaJIT, its JIT on, then off | 30 ns, 29 ns | | 16 ms, 139 ms |

What the counting of steps costs a program that sets no limit: 1.6% of the processor cycles over 32 programs
(geometric mean; 0.7% more instructions), and up to 6% on loops that do nothing but call a member of a short String.

A call returns after the collector has walked what the runtime keeps, when that is small ([memory.md](memory.md), "The
collector"). A host that makes thousands of calls a frame makes the runtime with `gc_idle_only` (or
`FROGLET_GC_IDLE_ONLY=1`) and calls `<lib>_memory_collect(runtime, 0)` once a frame.

## Tests

`Tools/FrogCliSelfHost/tests/MachineLimits.sh <frog> <work folder> [runners]` (limits, sandbox, two copies, thousands of
changed files), `Embedding.sh` (the Python and Java samples), and `Tools/FletVm/bench/calls.sh` for the figures.
