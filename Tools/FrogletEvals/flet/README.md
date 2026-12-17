# frog-evals in Froglet

The evaluation harness of `Tools/FrogletEvals` (the C# tool `frog-evals`), written in Froglet. It gives a model the
tasks of a suite under conditions, grades each reply, sends the feedback back for up to `maxRounds` rounds, and writes
`results.jsonl`, `summary.md`, `summary.json` and the `attempts/` tree, the same files as the C# tool.

It runs on `frog run` and grades with an external `frog` (`--frog`): the candidate is compiled and run by that frog,
under a manifest that forbids every capability, with a time limit and an output limit. It never links the C#
compiler.

Ported: `list`, `verify`, `prompt`, `run`, `report`, `compare`, with the C# names, options and defaults. Not ported:
`repair` (and the repair box it drives).

## Running it

`frog-evals` (next to this file) runs `src/main.flet` with frog and exits with the harness's own status (0, 1 when
`verify` finds problems, 2 for an error), because `frog run` itself exits 0 when a program ends normally.

```bash
cd Tools/FrogletEvals/flet
./frog-evals list                      # frog from PATH runs the harness and grades
FROG_EVALS_HOST=/path/to/frog ./frog-evals verify --frog /path/to/frog
```

`FROG_EVALS_HOST` names the frog that runs the harness (default `frog`); `--frog "<command>"` names the one that
grades (default `frog`). They are separate choices: candidates can be graded by another frog than the one that
runs the harness.

PowerShell (untested: the harness needs bash, `timeout`, `setsid` and `mktemp`, so it runs on Linux or macOS, or
under WSL or Git Bash on Windows):

```powershell
cd Tools\FrogletEvals\flet
bash ./frog-evals list
$env:FROG_EVALS_HOST = "C:\path\to\frog.exe"; bash ./frog-evals verify --frog "C:\path\to\frog.exe"
```

## Commands

Every option is `--name value`; the only switch is `--allow-unsandboxed`. The suite defaults to
`../suites/froglet-core`; relative paths are read from the folder the command runs in.

New options, on every command that grades (`verify`, `run`):

| option | default | what |
| --- | --- | --- |
| `--frog "<command>"` | `frog` | the frog that compiles and runs candidates; a command line (words split on spaces) |
| `--grade-parallel N` | CPU count, at most 8 | how many grading runs at once |
| `--grade-timeout S` | 120 | seconds before a grading run is stopped (the C# grader has no wall limit) |

### list

```
$ ./frog-evals list
Suite froglet-core (Froglet), /home/agent/worktrees/p3-fix/Tools/FrogletEvals/suites/froglet-core

25 tasks:
  basics-average-floor               Write a function `averageFloor` that takes a list of integers and returns their…
  basics-fizzbuzz                    Write a program that prints the numbers from 1 to 20, one per line, except that…
  ...
```

### prompt

```
$ ./frog-evals prompt --task basics-gcd --condition bare-check
---- system ----
You write Froglet, a statically checked scripting language whose source files end in .flet. Write a complete .flet file that does what the task asks.

---- user ----
Write a function `gcd` that takes two integers, each zero or positive, and returns their greatest common divisor as an integer. `gcd(n, 0)` and `gcd(0, n)` are `n`, and `gcd(0, 0)` is `0`.

Reply with the complete .flet file in one ```froglet code block and nothing else. Do not add example calls or prints unless the task asks for them.
```

### verify

```
$ ./frog-evals verify --suite ../suites/froglet-core
froglet-core: 25 tasks verified, 10 conditions.
```

### run

```
$ ./frog-evals run --model /tmp/fake-nocompile.json --tasks basics- --conditions bare,bare-check --out /tmp/run1
fake-nocompile: 4 tasks × 2 conditions × 1 trial(s) = 8 attempts → /tmp/run1
  [1] bare / basics-average-floor #1: not solved (CompileError)
  [2] bare / basics-fizzbuzz #1: not solved (CompileError)
  [3] bare / basics-gcd #1: not solved (CompileError)
  [4] bare / basics-pad-left #1: not solved (CompileError)
  [5] bare-check / basics-average-floor #1: not solved (CompileError)
  [6] bare-check / basics-fizzbuzz #1: not solved (CompileError)
  [7] bare-check / basics-gcd #1: not solved (CompileError)
  [8] bare-check / basics-pad-left #1: not solved (CompileError)

# frog-evals: froglet-core

| Model | Condition | Attempts | Pass at round 1 | 95 % range | Solved | Rounds when solved | Input tokens / attempt | Output tokens / attempt | Tokens per solved task |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| fake-nocompile | bare | 4 | 0 % | 0 %–49 % | 0 % | – | – | – | – |
| fake-nocompile | bare-check | 4 | 0 % | 0 %–49 % | 0 % | – | – | – | – |

A dash in a token column: the model reported no token counts. Characters sent and received, per attempt:

| Model | Condition | Characters sent | Characters received |
|---|---|---:|---:|
| fake-nocompile | bare | 583 | 53 |
| fake-nocompile | bare-check | 3224 | 159 |

## How first answers fail

- **fake-nocompile / bare**: does not compile 4; codes: FLET1103 ×4.
- **fake-nocompile / bare-check**: does not compile 4; codes: FLET1103 ×4.

## Pass at round 1 by category

| Model | Condition | basics |
|---|---|---:|
| fake-nocompile | bare | 0/4 |
| fake-nocompile | bare-check | 0/4 |

Written: /tmp/run1/summary.md
```

`/tmp/fake-nocompile.json` is a fake profile (below). `--model reference` answers with each task's
reference solution; a profile is a `.json` path, or a name looked up in `./models` and then in `../Models`.
`--parallel N` (default 1) keeps N attempts in flight. A run folder that already holds `results.jsonl` is resumed:
attempts already written without an error are skipped. The feedback of round 1 of `basics-gcd` under `bare-check`:

```
The file does not compile (3 errors).

FLET1103 at line 1, column 13: Expected IdentifierToken, found OpenBraceToken.
    fun broken( {

FLET1103 at line 1, column 13: Expected CloseParenthesisToken, found OpenBraceToken.
    fun broken( {

FLET1103 in the code that checks your file: Expected CloseBraceToken, found EndOfFileToken.
```

### report

Rewrites `summary.md` and `summary.json` from a run folder's `results.jsonl` and prints the summary:

```
$ ./frog-evals report --out runs/usage-text

# frog-evals: froglet-usage

| Model | Condition | Attempts | Pass at round 1 | 95 % range | Solved | Rounds when solved | Input tokens / attempt | Output tokens / attempt | Tokens per solved task |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| reference | bare | 56 | 100 % | 94 %–100 % | 100 % | 1.00 | – | – | – |
...
Written: runs/usage-text/summary.md
```

### compare

```
$ ./frog-evals compare --a runs/reference --b runs/nocompile
# frog-evals: comparison

25 tasks in both runs.

| Suite | Model | Condition | Attempts | Pass at round 1 | 95 % range | Solved | Cost per attempt | Cost per solved task |
|---|---|---|---:|---:|---:|---:|---:|---:|
| froglet-core | reference | bare | 25 | 100 % | 87 %–100 % | 100 % | 986 chars | 986 chars |
| froglet-core | reference | skill | 25 | 100 % | 87 %–100 % | 100 % | 4432 chars | 4432 chars |
| froglet-core | fake-nocompile | bare | 25 | 0 % | 0 %–13 % | 0 % | 686 chars | – |
| froglet-core | fake-nocompile | bare-check | 25 | 0 % | 0 %–13 % | 0 % | 3533 chars | – |
...
```

## Fake profiles

The tests never call a model. `tests/fake/fake.sh` is a fake model for a `command` profile:

```json
{"name": "fake-wrong", "kind": "command",
 "command": ["bash", "/abs/path/tests/fake/fake.sh", "wrong", "/abs/path/suites/froglet-core", "0", ""],
 "stdin": "{prompt}", "timeoutSeconds": 60}
```

Arguments: `<mode> <suite folder> [seconds] [log]`. It finds the task from the first line of its prompt and prints:
`reference` (the reference solution), `nocompile`, `wrong` (the task's `wrong*` file, else the next task's
solution), `nocode` (an empty fence), `fail` (exit 1 with a message on stderr), `slow` (waits `seconds`, then answers
as `reference`; with `log`, appends `start`/`end` lines with times). `tests/common.sh` writes such profiles
(`fake_profile`). `scripted` profiles work as in C# (`tests/suites/sandbox/sandbox-fake.json`).

## Tests

Each prints a last line `N of M`. They compare with the C# harness (`CSHARP_EVALS`, default
`../bin/Debug/net10.0/Froglet.Evals.dll`) and grade with `FROG` (default: the repository's C# frog when built).

| test | what it checks | last line on the committed tree |
| --- | --- | --- |
| `parity_prompt.sh` | `prompt` byte for byte: every froglet-core task under its 10 conditions, 50 froglet-usage tasks under its 8 | 650 of 650 |
| `parity_verify.sh` | `verify` on froglet-core and froglet-usage: the same verdict per task and the same final line | 429 of 429 |
| `parity_run.sh` | `run`: reference on froglet-core (10 conditions), then fake reference, nocompile, wrong, nocode, fail (exit 1) and timeout profiles on 20 tasks; results.jsonl (without elapsedMs), summary.json, summary.md and attempts/ file for file | 7 of 7 |
| `sandbox.sh` | candidates that read a file, write a file, start a process, read an env var, reach the network, the machine, native code or stdin, loop forever, print without end: same outcome as C#, nothing written, output bounded, same files | 14 of 14 |
| `long_child.sh` | std.process stops a 45 s child (FLET3005); a 45 s fake model still answers; a profile's 10 s timeout stops it | 6 of 6 |
| `parallel.sh` | 12 tasks, a fake model of 3 s: `--parallel 1` and `--parallel 6`, calls in flight, time, same files | 4 of 4 (45.5 s at 1, 8.3 s at 6, 6 calls at once) |
| `parity_python.sh` | python-core (the command grader): verify, reference and four fake profiles | 6 of 6 |
| `report_compare.sh` | `report` and `compare` on three run folders, every pair | 9 of 9 |

## How it works

- Model calls and grading runs are jobs: a `job.sh` started detached (`setsid bash job.sh &`) in a work folder under
  `$TMPDIR`, which times its body and writes a marker `ended/<id>` when done. The harness waits on the markers. So a
  child is never bounded by std.process's 30 s limit (FLET3005), and N calls really run at once.
- A model call runs under `timeout -k 5 <timeoutSeconds>` of its profile; a grading run under
  `timeout -k 5 <--grade-timeout>`, with standard output cut at 1 MiB and standard error kept to 1 MiB.
- The candidate's folder holds `candidate.flet` and a `project.pad` that forbids ffi, fs, env, net, process and
  system: frog refuses such code at compile time (FLET1739). Before frog runs, the harness refuses itself the
  modules the C# engine does not provide (FLET1725, with the C# text) and `extern` functions (FLET1850), so the
  verdicts and feedback are the C# ones.
- frog's stderr (`error CODE: message`, `--> file:L:C`, `= help:`) is parsed back into the C# feedback formats.
- The program's arguments come from `FROGLET_PROGRAM_ARGS`; the exit status goes to the file `FROG_EVALS_STATUS`
  names, which `frog-evals` reads.

## Differences from the C# tool

Measured with the tests above; everything not listed gave the same bytes.

- **Grading goes through an external frog.** The C# grader compiles in its own process; this one parses frog's
  standard error back into the C# feedback. Same codes, messages, order and feedback on every suite tested
  (froglet-core, froglet-usage's 402 references, the fake profiles), but a frog whose messages differ gives
  different feedback.
- **Modules.** The C# engine has no std.cli, codec, dom, env, fory, fs, http, json, plugins, process, project, system
  or trace (FLET1725); frog has them all. The harness refuses those includes and imports itself with the C# text,
  and `extern` functions with the C# FLET1850. Two include lines still differ (a 25-module test): `std.unbound`
  gives FLET1739 (the manifest forbids process) where C# gives FLET4202, both compileError; `include std.core`
  gives FLET1302 in both, with a different temporary path in the message. A refusal the text check misses is still
  refused by the manifest, as compileError FLET1739.
- **Time.** C# has no wall limit; here a grading run that takes longer than `--grade-timeout` (120 s) is
  budgetExceeded with "the run was stopped after N s". The instruction budget (`--max-instructions`) is frog's.
- **Output.** The C# engine cuts a program's output at 64K characters; here frog's output is cut at 1 MiB and then
  at 64K characters, so the comparison sees the same text.
- **elapsedMs** is measured around the job (process start included), so it is larger than the C#'s; the tests leave
  it out.
- **Explanations** (`*-explain` conditions) come from `frog mcp` (frog_explain), the C# grader's catalogue; with a
  frog that has no MCP server, from `frog explain --json`, whose texts differ.
- **The refusal of a command-graded suite without `--allow-unsandboxed`** says "the froglet grader runs code under
  frog with no file, network, process or native access" where C# says "on Froglet's VM".
- **Not ported:** `repair`. The `openai` profile kind is ported but untested (the tests never call a model).
- Runs at `--parallel N` finish in another order, so `results.jsonl` lines are in another order (as in C#).
