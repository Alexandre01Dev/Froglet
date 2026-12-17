# Parity.sh: the Froglet-written frog against the C# engine

`Parity.sh` builds the programs of the evals suites with the Froglet-written `frog` and compares what they print with
what the C# engine prints for the same program (`frog run --vm`). The checkpoint-2 measure is the 502 programs of
`froglet-usage` (402), `froglet-core` (25), `froglet-wide` (60) and `froglet-exam` (15), in that order.

Setup, from the repository root on Linux:

```bash
dotnet publish Tools/FrogCli -c Release -o /tmp/frog-cs -v q -nologo   # the C# frog, the reference
# A Debug build gives the same lines, but its stage 1 of the bootstrap ran past 12 minutes (Release: about 6.5).
OUT=/tmp/sc CSFROG=/tmp/frog-cs/frog \
    bash Tools/FrogCliSelfHost/selfcompile.sh --bootstrap --runs 0   # the self-compiled frog: /tmp/sc/frog
CS=/tmp/frog-cs/frog
S=~/worktrees/froglet-evals/Tools/FrogletEvals/suites
SUITES="$S/froglet-usage $S/froglet-core $S/froglet-wide $S/froglet-exam"
```

## The 502 with the self-compiled frog (no C# engine in the builds)

Four chunks of at most 130 programs; the C# lines are cached in the work folder.

```bash
for from in 0 130 260 390; do
    bash Tools/FrogCliSelfHost/tests/Parity.sh $CS /tmp/parity-native $SUITES --native /tmp/sc/frog --from $from --count 130
done
```

## The same with the CLI hosted on the C# IL tier

One `frog run --il` process builds the whole chunk.

```bash
for from in 0 130 260 390; do
    bash Tools/FrogCliSelfHost/tests/Parity.sh $CS /tmp/parity-hosted $SUITES --hosted --from $from --count 130
done
```

## Model answers: --candidates

A run folder of the evals tool holds `attempts/<condition>/<task>/t1-r1.flet`. Each one is composed with its task's
driver and graded against the lines of the task's solution on the C# engine. Only ids and counts are printed.

```bash
bash Tools/FrogCliSelfHost/tests/Parity.sh $CS /tmp/parity-cand $S/froglet-usage $S/froglet-core \
    --native /tmp/sc/frog --candidates <run folder> --from 0 --count 130
```

`<work>/candidates.tsv` has one line per condition and task, with one of these outcomes: `passed`, `compileError`,
`wrongOutput`, `runtimeError`, `timeout` or `missing`.

## Output

The last native chunk (programs 390 to 501: the end of froglet-wide, then froglet-exam), 17 December 2026:

```
references: 112 programs, 0 s
builds: 112 programs, 15 s (native)
    112 same
112 of 112 programs give the C# engine's lines
```

The four native chunks took 18 s, 14 s, 69 s and 16 s, with the C# lines already cached. A hosted chunk of 112
took 119 s. Here is `--candidates` on a test run folder: its `solution` condition holds each task's own solution, and
its `wrong` condition holds the task's `wrong-*.flet`.

```
references: 130 programs, 15 s
builds: 260 programs, 29 s (native)
solution: passed 130
wrong: runtimeError 25, passed 5, wrongOutput 100
260 candidates graded in 2 conditions
```

Each line of `<work>/results.tsv` is: id, then `same`, `compile`, `run<rc>` or `differs`, then the first error line.
A chunk's binaries are removed once it is graded, unless `--keep` is given. The object cache under `<work>/home` is
made anew on every run.

Known limit: on some wrong programs the native build is more lenient than the C# engine. It lacks some run-time checks,
and it has no instruction budget. So a candidate can pass here and fail under the evals grader: see
`HANDOVER-p2-native-parity.md`.
