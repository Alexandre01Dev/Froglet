# Diagnosing a Froglet program with Tracy

A small program, a capture of it, and a script that reads the capture back. The full documentation is
[Docs/froglet/tracy.md](../../../Docs/froglet/tracy.md).

| File | What it is |
|---|---|
| `diagnose.flet` | The program: a loop of 40 frames that moves particles, computes `fib(12)` and uses `std.trace` |
| `read_trace.py` | Reads the `trace.json` of a diagnosis and prints it as text (Python's standard library only) |
| `sample-trace.json` | A `trace.json` captured from `diagnose.flet`, cut to 400 events, to read without Tracy |
| `sample-trace.txt` | What `read_trace.py` prints for the sample |
| `overhead.flet` | The program `scripts/tracy-overhead.sh` times with and without the profiler |

## Capture

```
frog diagnose Examples/Froglet/tracy/diagnose.flet --output report
```

`frog diagnose` builds the program natively with a Tracy zone in every Froglet function, runs it under Tracy's
capture tool and writes a report folder: `capture.tracy` (for Tracy's viewer, release 0.14.1), `trace.json` (the same
capture as Chrome trace events), `resume.md` and `logs.txt`. The first run fetches Tracy 0.14.1 from its official
repository and builds its capture tool, which takes a few minutes; it needs a C and a C++ compiler and cmake.

To watch the program live instead, start Tracy's viewer and run
`frog run --native --tracy --tracy-wait Examples/Froglet/tracy/diagnose.flet`.

## Read it back

```
python3 Examples/Froglet/tracy/read_trace.py report/trace.json
```

Without Tracy, the sample gives the same kind of output:

```
python3 Examples/Froglet/tracy/read_trace.py Examples/Froglet/tracy/sample-trace.json
```

```
program, captured with Tracy 0.14.1: 216.8 ms, 18807 zones

Froglet functions, the most time in their own code first:
  fib        Examples/Froglet/tracy/diagnose.flet:10   18600 calls      1.180 ms in itself
  labels     Examples/Froglet/tracy/diagnose.flet:34       4 calls      0.122 ms in itself
  …

trace.measure:
  simulate     40 times      0.012 ms
  think        40 times      1.183 ms

trace.frame:
  frame        40 frames, median 0.030 ms, longest 0.150 ms

trace.plot:
  farthest     40 points, from 1.608 to 64.32
  …
```

Of the 216.8 ms, the first 215 are Tracy starting inside the program; the program's own run is the last 1.4 ms.

## What the program shows

- Every function (`fib`, `spawn`, `step`, `labels`, `main`) is a zone with its name and the line of its declaration.
- `trace.measure("simulate", fun() { … })` and `trace.measure("think", …)` are named zones.
- `trace.plot("farthest", value)` is a plot; `trace.frame()` ends a frame; `trace.mark("start", detail)` and each
  printed line are messages.
- Each allocation carries its call stack, so the memory still held at the end is listed by Froglet function and line.

## Checked by

`Tests/Froglet.Tests/TracyExampleTests.cs` (the program runs and traces what the sample shows, the sample's zones
are the program's functions at their lines, the reader prints `sample-trace.txt`), and for real, with Tracy,
`scripts/tracy-check.sh <frog>`.
