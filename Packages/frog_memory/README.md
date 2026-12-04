# frog_memory

A soft memory budget for a Froglet program, from [frog-memory](docs/how-it-works.md#where-the-c-library-comes-from):
a budget for the whole program, shared out over a tree of nodes (an application, its pages, their frames), accounts
that count bytes, **releasers** the budget asks for memory when it is tight, and a last-resort **stop** per node.

```sh
frog add frog_memory          # a package name is an import root: `_`, not `-` (FLET1513)
```

It builds frog-memory's C library when it is installed and calls it through `extern`, so the project grants it the
`ffi` capability (`frog add` asks). It is an ordinary library a program chooses: the Froglet runtime does not depend
on it, and a host that embeds Froglet worlds keeps its own frog-memory (frog-memory's
`docs/FROGLET-CONTRACT.md`).

## Example

```froglet
import frog_memory.{Governor, Node, Account, Pressure, Visibility};

var gov = Governor(10 * 1000 * 1000);            // a 10 MB budget: the soft limit is 8 MB
var images = gov.root().account("decoded images");
images.setReleaser(fun(max: Int): Int {          // the budget asks for `max` bytes
    Int given = min(max, images.usage());
    images.sub(given);                           // drop that much of the cache
    return given;
});
var page = gov.root().child("page", hard: 3 * 1000 * 1000);
var script = page.account("script heap");
page.setStop(fun(usage: Int, hard: Int): Bool {  // the page stayed over 3 MB: close it, not the program
    page.destroy();
    return true;
});

for (frame in 0..60) {
    images.add(500 * 1000);                      // what the frame allocated
    gov.tick();                                  // a pass if one was asked for, then the releasers and stops
}
print(gov.root().stats().usage <= 8 * 1000 * 1000);   // true
gov.dispose();
```

`examples/frame_loop.flet` is a longer run, with system pressure and a page stopped, and
`examples/worker.flet` a worker thread with memory of its own; `tools/test.sh` checks what both print
(`examples/*.out`). [docs/examples.md](docs/examples.md) has one example per public member, each run by the
tests.

## What it gives

| | |
|---|---|
| `Governor(budget, thread: 1)` | a governor and its root node (`root()`), owned by this thread; `setBudget`, `setTimeouts`, `setPressureSettings`, `dispose` |
| `Governor.attach(handle, thread)` | another thread's view of the same governor (a worker's) |
| `gov.tick()` | what a frame calls: a pass if one was asked for, then `runJobs()` |
| `gov.govern()`, `gov.runJobs()`, `gov.waiting()` | the same in two steps |
| `node.child(name, hard:, softPct:, sharePct:)`, `node.account(name)` | the tree: limits of its own, or a share of the parent's |
| `account.add`, `sub`, `set`, `tryAdd`, `usage`, `stats` | the counters (`add` and `set` say when the account crossed its threshold) |
| `account.setReleaser(fun(max): given, cost:, visibility:)` | gives memory back when asked; cheap and hidden first |
| `node.setStop(fun(usage, hard): Bool)` | the last resort: close what the node holds |
| `gov.signalPressure(level)`, `gov.pressure()`, `gov.watchSystem()` | system memory pressure, signalled by you or by the system watcher |
| `gov.events()` | the black box: limits crossed, releases, stops, pressure |
| `processMemory()` | the process's memory as the system counts it |

## Threads

A releaser or a stop is a Froglet function, so it runs on the thread of the Froglet runtime that registered it,
never on a thread of the C library. The library posts each call as a job tagged with the thread of the account or
node; that thread runs its jobs when it calls `runJobs()` or `tick()`. A worker attaches its own view
(`Governor.attach(handle, 2)`), and the accounts and nodes it makes through it are its own. Rules and their reasons:
[docs/threads.md](docs/threads.md).

## Limits

- **No probes.** frog-memory can ask a function for an account's usage at each pass, on the pass's thread; a
  Froglet function cannot run there. Measure the usage yourself and `set` it (a Froglet world's usage is
  `bytes + collector_bytes`, read at its safe point).
- **Pressure is a signal, not a state**: it counts at the next pass only, and the system watcher repeats it while it
  lasts (`refireMs`, 5 s by default).
- **One copy of the C library per package install**: a program that also links frog-memory another way (a host)
  has two separate libraries, each with its own 16 governors.
- **Platforms**: Linux x64 (clang) and Windows x64 (MinGW gcc; not yet clang) are built and tested; macOS builds frog-memory's macOS sources but has not
  been run.
- **Licence**: none yet. frog-memory's licence is its owner's decision (pending); until then the manifest has no
  `license` line and a registry refuses the package. `tools/test.sh` checks the packing with a placeholder licence
  in its temporary copy only.

## How it is built and tested

[docs/how-it-works.md](docs/how-it-works.md): where the C comes from, why the callbacks became jobs, the adapter
`csrc/ffm.c`, and the tests (`frog_memory_test.flet`, every example, the mutation pass of `tools/mutate.py`).

```sh
Packages/frog_memory/tools/test.sh                     # FROG=/path/to/frog if not this checkout's
python3 -I Packages/frog_memory/tools/mutate.py --frog <frog> --report report.md
Packages/frog_memory/tools/vendor.sh ~/src/frog-memory # update csrc/fm/ from a frog-memory checkout
```
