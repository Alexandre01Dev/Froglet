# How frog_memory is built, and why

## Where the C library comes from

frog-memory is a C11 library (repository `alexandre/frog-memory` on the forge): a governor per program, a tree of
nodes with hard and soft limits, lock-free accounts, ordered releasers, a thread dispatcher, the operating system's
pressure signals, and an event log. It also has Rust and C# bindings; this package is its Froglet binding.

`csrc/fm/` is a copy of its sources, flat (the header next to the `.c` files, because `frog` puts one folder on the
include path), made by `tools/vendor.sh <frog-memory checkout>`; `csrc/fm/VERSION` names the commit. The copy is
never edited here: a change goes to frog-memory, then is copied again. `frog install` builds the copy and
`csrc/ffm.c` into one shared library, `frog_memory_native` (`native … source csrc …` in the manifest), with the
compiler it finds (clang first), `-std=c11 -O2 -Wall`, and `-DFM_BUILD_SHARED` so the `fm_*` functions are exported.
Every platform file is listed; each compiles to nothing on the other platforms (`fm_os_win32.c` is empty on Linux).

Why a copy rather than a prebuilt library per platform: `frog` builds C sources for the machine it runs on, so one
package serves Linux, Windows and macOS without a download, and the code a user runs is the code in the archive.

## The callbacks became jobs

frog-memory calls its host back through C function pointers. Froglet's `extern` cannot pass a Froglet function as
one, so every callback became something Froglet comes to fetch:

| frog-memory calls | `csrc/ffm.c` does | Froglet reads it with |
|---|---|---|
| the dispatcher (a releaser or a stop for thread *t*) | appends the job to its governor's queue (or replaces the queued, expired job of the same account or node) | `ffm_job_take(gov, t)` in `runJobs()` |
| the wake callback (a pass is wanted) | raises a flag | `ffm_gov_woken` in `tick()` |
| the event callback | keeps the last 256 in a ring, counts the others | `ffm_event_take` in `events()` |
| a releaser, a stop | a placeholder that is never called | (the Froglet function, run between the two steps) |

A job is then run in two steps, `fm_job_begin` and `fm_job_end`, which frog-memory gained for this
(`fm_job_run` is the same two steps around a C callback). Between them the Froglet function runs on the thread
that took the job. Begin says what the job asks (the bytes for a release; the usage and hard limit for a stop) and
takes it, so it runs once; end counts what came back: the releaser's answer, never more than the account held at
begin, or the measured drop of the account if that is larger. Until the end, the account is not asked again,
unless the job outlives the job timeout (`setTimeouts`, 5 s by default) counted from its begin: it is then lost
(`EventKind.JobLost`), the account can be asked again, and the late end counts nothing.

The placeholder must never run: frog-memory calls a releaser in place when its account's thread tag is 0, so
`ffm_account_set_releaser` refuses tag 0, the Froglet side refuses a stop on the root (tag 0) and on a node whose
tag it does not know, and `Governor` refuses tag 0 for itself.

## The rest of the adapter

`extern` passes numbers, `Bool`, `String` and flat records of numbers, but not a pointer to a struct, nor a struct
holding a name. So `csrc/ffm.c` also:

- takes limits as three integers and builds `fm_limits` (`ffm_node_create`, `ffm_node_set_limits`), and the
  pressure settings as ten (`ffm_gov_set_pressure`);
- returns statistics as records of `int64_t` (`ffm_node_stats`, `ffm_account_stats`, `ffm_process_memory`) and the
  name separately (`ffm_last_name`, per thread);
- wraps `fm_govern` to note the pressure level the pass took into account (`ffm_govern`, `ffm_gov_level`).

The simple calls (`fm_account_add`, `fm_account_sub`, `fm_node_destroy`, `fm_gov_set_budget`…) are declared directly
on frog-memory's own functions. Handles are 64-bit integers and cross as `Int`.

On the Froglet side, `frog_memory.flet` keeps, per `Governor` view, a map from account handle to releaser and from
node handle to stop. It turns negative statuses into `Error("FrogMemory", "<what>: <frog-memory's text>")`, except
where the status is an answer: `govern()` returns false for "a pass is running", `tryAdd` false for "the hard limit
would be exceeded".

## Decisions

- **Views, not a shared object.** Workers share no mutable object, so a `Governor` cannot be shared; a handle can.
  A view per thread, with that thread's tag, is what makes "the releaser runs where it was registered" true by
  construction.
- **`tick()` rather than a thread of our own.** The library never runs Froglet code by itself; the program says
  where and when (once per frame, once per turn of a loop), which is what a UI program needs anyway.
- **Probes left out.** A probe runs during the pass, on the pass's thread: it cannot be a Froglet function. `set`
  does the same job from the owner's side.
- **No clock override, no `--memory-budget` parser.** The tests use real time; a program that wants a budget from
  its command line reads it itself and passes the number.
- **A ring of 256 events.** Enough for a frame's worth of events; a program that reads `events()` rarely loses the
  oldest, and `droppedEvents()` says how many.

## How it is tested

`tools/test.sh` runs everything, in a temporary copy with its own `FROG_HOME`:

- `frog_memory_test.flet`, 33 tests against the real library: lifetimes and views, the 16-governor limit, limits and
  sums with the bounds of every argument, the counters, releases asked and run, answers clamped and drops measured,
  the order (hidden, then cheap), a throwing releaser, stops, two views on one thread each running only their own
  jobs, **a worker thread whose releaser runs on the worker's OS thread and never on the main one**, the adapter's
  name buffer kept per thread, `tick` running a pass only when one was asked for, pressure levels and settings,
  events and the ring (oldest first after it overflows), a full job queue, stale jobs, cleanup; and the adapter on
  its own: arguments beyond 32 bits, tag 0, handle 0, the longest name, the ring after a partial read, a job taken
  from the middle of a full queue, two threads governing at once, a view's dispose, handles of another governor,
  an expired job replaced in the queue;
- every example of the doc comments and of the README (`tools/examples.py --run`), compared line by line with the
  output its comments give; `docs/examples.md` must be what the doc comments give;
- `examples/frame_loop.flet` and `examples/worker.flet`, compared with their `.out` files;
- `frog doc` and `frog publish --dry-run` (with a placeholder licence in the copy, see the README).

`tools/mutate.py` is the mutation pass (rule 6b): one operator, constant, error return or condition at a time in the
Froglet functions and in `csrc/ffm.c` (rebuilt for each), killed when the tests fail. Its last result is in
[mutants.md](mutants.md). frog-memory's own sources are tested and mutated in its repository (C tests, sanitizers,
fuzzing; `fm_job_begin`/`fm_job_end` in `tests/t_steps.c`).

Platforms: Linux x64 (clang) on the agents' machine; Windows x64 with MinGW gcc 13.1 on the PC (clang is not installed there, so the Windows clang build is not verified); macOS not run.
