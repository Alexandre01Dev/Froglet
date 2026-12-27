# Compare local programs with `frog bench`

Use the self-hosted `frog` and programs you trust. This command builds and
runs code with your account's permissions. It never uploads measurements.

```sh
frog bench walk.flet
frog bench walk.flet --entry main --vs walk.cpp -- 50000
frog bench walk.flet --vs walk.rs --vs walk.go --runs 12 --warmup 2 -- 50000
frog bench walk.flet --exe ./previous --memory --json -- 50000
frog bench local.flet --gc reference --gc static --vs local.rs --vs local.go --memory
```

Supply one to 32 programs. The first is the reference. Positional sources
come first, followed by `--vs` sources, then `--exe` paths. Use `--exe` for
an existing binary in any language, including the reference when comparing
only binaries. Arguments after `--` reach each program unchanged. For Froglet
sources that define an entry function, pass `--entry` as in `frog build`.

On macOS and Linux, each source is built once. The command uses `frog build
--native` for `.flet`, `cc -O3` for `.c`, `c++ -O3` for `.cpp` and `.cc`,
`rustc -O` for `.rs`, and `go build` for `.go`. Install the corresponding
tools on `PATH`. Use `--exe` for custom build flags, multi-file projects
in other languages or Windows. Build times include any compiler cache hits.

Each round starts every program once in a fresh process, rotating which
starts first. The default is one warm-up round followed by seven timed
rounds. Set `--warmup` to 0–100 and `--runs` to 1–1000. Use small,
deterministic text outputs. Every run, including warm-ups and memory probes,
must exit successfully and produce the same standard output as the first.
Whitespace matters. A mismatch stops the comparison without a ranking.

The median includes process startup and output capture. `Time / first` is
the program's median divided by the first median: 0.750 means it took 25%
less elapsed time. Choose inputs large enough that startup is a small part
of each run. Keep inputs, algorithms and thread counts comparable.

`--memory` adds one separate run with `/usr/bin/time` on macOS or GNU/Linux.
Peak resident set size (RSS) includes runtime memory and code pages.
It cannot tell how many bytes the program allocated or kept after a phase.
`--json` emits `frog-bench/1` with `buildUs`, `samplesUs`, `medianUs`,
`relativeTime` and, when requested, `peakRssBytes` for each program.
An existing executable has `buildUs` equal to zero.

## Debugging graph lifetimes

`--gc` applies to Froglet sources. Repeat it with distinct values to build
one executable per policy, in option order. Each JSON row for a selected
policy has a `gc` field. `reference` disables the local graph optimization;
`auto` is normal compilation; `static` also checks that the ordinary path
of the entire program belongs to the supported subset. It fails the build
if it cannot establish that fact. The option never disables reclamation of
an arbitrary graph. See the [reproducible comparison](../benchmarks/graphs/README.md)
for the scope of the proof and the separate dynamic experiment.
