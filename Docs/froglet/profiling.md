# Find out where a native program spends time

Run the sample from `Examples/Froglet/profiling` with a native Froglet toolchain and Clang.

```sh
frog diagnose main.flet
```

The program prints `10`. Look for `sumTo` in `build/diagnostics/profile.json`.
It ran four times, once each for 4, 3, 2 and 1. Change 4 to 5 in the last line
and run the command again. The new report goes in `build/diagnostics-2`.
Use `-o` or `--output` to choose a new directory. An existing one is refused.

```sh
frog diagnose main.flet --output build/profile --slow-ms 5
```

Use `--entry name` to choose a function. Put the program's arguments after `--`.
The command builds a fresh, instrumented native executable, then runs it once.
No package, import or account is required. If an older shell still sets
`FROG_DIAGNOSE_TOOL`, unset it or add `--profiler builtin` to bypass that adapter.

## Read the measurements

- `compileUs` measures the build. `executionUs` measures the instrumented run inside the child, in microseconds.
- `peakRssBytes` is the peak resident size of the child process, including profiling overhead. `peakHeapBytes`, `allocations` and `collections` come from the Froglet runtime. The allocation count does not identify individual allocation sites.
- `functions` records main-thread function bodies that actually ran. `<top>` is the program's top level. Use `id` to distinguish functions with the same name within one report.
- `calls` counts completed calls. `totalNs` includes nested calls. `selfNs` excludes them. `maxNs` is the longest single call. `slow` means at least one call took `--slow-ms` or more (10 ms by default).
- `exitCode` belongs to the program. `observersOk` records whether the external profilers finished successfully. Check the command's status too. A build or startup failure can leave an incomplete directory.

Times can round to zero for calls below the clock's resolution. Recursive calls
overlap in `totalNs`. Adding those durations counts some work more than once.
The instrumentation changes optimization choices and adds overhead. Worker
thread calls and native library internals are outside this event stream.

## Compare release executables

Use `frog bench` for repeated, independent launches. The published simulation
and prime-number examples build with `--native --release` and time the executable
outside the process. This includes startup and output and excludes compilation.

```sh
frog build --native --release main.flet -o sample
frog bench --exe ./sample --warmup 3 --runs 18 --json
```

Keep the same inputs, toolchain and conditions when comparing two samples.
The separate peak RSS series in the benchmark suite uses nine additional launches.
A single diagnostic report does not reproduce those medians.

## Add a profiler

The local kit has two optional packages. Use only a library you trust.
Granting `ffi` allows native code to run with your permissions. From the kit root, run

```sh
frog profiler install ./Packages/canon/timeline-profiler --allow-capability ffi
frog profiler install ./Packages/canon/tracy-profiler --allow-capability ffi
frog profiler list
cd Examples/Froglet/profiling
frog diagnose main.flet --profiler timeline --profiler tracy --output build/both
```

Both observe the same execution. Look under `build/both` for

| File | Contents |
| --- | --- |
| `profile.json` | The built-in measurements |
| `timeline/timeline.json` | Function entry and exit events in Chrome trace format |
| `tracy/capture.tracy` | A capture for the matching Tracy viewer |
| `tracy/trace.json` | Converted events and zone totals |

`--profiler timeline,tracy` selects the same pair. A full ID such as
`--profiler canon.tracy-profiler` also works. `--seconds` (1–86400, default 2)
and `--stack-depth` (0–62, default 16) configure the subscribers. Tracy can miss
the end of a long call when the capture window ends. Increase `--seconds` if needed.
Timeline records the entire stream. A duplicate or missing provider stops the command
before the program runs. Capture files can include host information.

```sh
frog profiler remove tracy
frog profiler remove timeline
```

Profiler registration is local to `FROG_HOME` (normally `~/.frog`). A project cannot
activate a native observer by declaring a dependency. If you also need the package's
Froglet metadata, use a local folder dependency and `frog install`. The package ID
uses a hyphen, while the import uses an underscore.

```froglet
import canon.tracy_profiler.{profilerId, tracyVersion};
print(profilerId());
print(tracyVersion());
```

## Write a subscriber

Use the [timeline example](../../Packages/canon/timeline-profiler/README.md)
as a starting point. Give the package an ID of the form `owner.name-profiler`
and declare only the `ffi` capability. Put the library and any helper files
in a flat `native/<platform>-<cpu>` directory. The loader expects `libprofiler.dylib`
on `osx` or `libprofiler.so` on `linux`, with `arm64` or `x64` as the CPU.
The ready-made binaries target macOS arm64. Use the package build scripts elsewhere.

Export these four C symbols. In C++ use C linkage.

```c
#include <stdint.h>
int frog_profiler_start_v1(const char *bin_dir, const char *report_dir, int seconds, int depth);
void frog_profiler_enter_v1(uint32_t id, const char *name, uint64_t ns);
void frog_profiler_leave_v1(uint32_t id, const char *name, uint64_t ns);
int frog_profiler_stop_v1(int exit_code);
```

Copy borrowed strings if they must outlive the callback. Return zero for success.
The startup callback receives an existing, empty report directory. Clean up after
a failed startup inside that callback. The runtime starts up to 16 observers in
selection order. It sends entry events in that order, then exit and stop events
in reverse order. Timestamps are monotonic nanoseconds since the run began.
If startup fails, already started observers are stopped and the application is skipped.
