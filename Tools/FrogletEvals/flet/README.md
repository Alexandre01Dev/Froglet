# frog-evals in Froglet

The evaluation harness of `Tools/FrogletEvals` (the C# tool `frog-evals`), written in Froglet. It gives a model the
tasks of a suite under conditions, grades each reply, sends the feedback back for up to `maxRounds` rounds, and writes
`results.jsonl`, `summary.md`, `summary.json` and the `attempts/` tree, the same files as the C# tool.

It runs on `frog run` and grades with an external `frog` (`--frog`): the candidate is compiled and run by that frog,
under a manifest that forbids every capability, with a time limit and an output limit. It never links the C#
compiler.

Ported: `list`, `verify`, `prompt`, `run`, `report`, `compare`, with the C# names, options and defaults, and `repair`,
whose box is `frog fix` of the Froglet-written frog instead of the C# rules (section [repair](#repair)).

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

New options, on every command that grades (`verify`, `run`, `repair`):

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

### repair

Replays a stored run through the repair box, with no model, as the C# `repair` does (`../README.md`, "The repair
box"), but the box is `frog fix` of the Froglet-written frog (`--fix-frog`), not the rules of
`../Repair/froglet-rules.json`. For each answered attempt it takes the first answer as stored
(`attempts/<condition>/<task>/t<trial>-r1.flet`) and grades it again. When the grader places an error in the answer
(it does not compile, or fails when run, at a line of the answer), a copy of it goes through
`<fix-frog> fix candidate.flet --report report.json` inside `../grader/sandbox.sh`: no network, nothing writable but
the job folder (also its HOME), no variable but `FROG_REPO_ROOT` and `FROG_JOBS=1`, 60 s and 4 GiB at most. What frog
fix wrote is graded again as `run` grades: by `--frog`, under the harness's manifest. An answer that passes or prints
a wrong result is not touched. It writes `repair.md`, `repair.jsonl` and the changed answers (`candidates/`) to
`<run>-repair` (or `--out`), refuses an `--out` inside the run, and prints `repair.md`.

Options: `--run` (required), `--suite` (the run's suite; default froglet-core), `--out`, `--parallel N` (jobs at once,
default 4; `--grade-parallel` is not read), `--frog` and `--grade-timeout` (as for `run`), `--fix-frog` (a name is
looked up on PATH and made absolute: the sandbox's PATH is `/usr/bin:/bin`), `--fix-target` (`bytecode`, the default:
`frog fix --bytecode`, which also repairs `s[i]` on a String and an untyped lambda where a typed function is expected,
the forms FletVm and the C# VM stop on; `native`: `frog fix` without it), `--fix-root` (the frog's
`FROG_REPO_ROOT`; default: the repository this harness is in). `--rules` is refused: the rules are frog fix's own
(`frog fix --list --rules`). Linux only: the sandbox needs user, mount and network namespaces (`unshare`, `prlimit`).

The files keep the C# names and columns. What differs: a rule is named as frog fix's report names it (a hint's
`hint.<code>.<words>`, a table's `<category>/<form>`); `before` and `after` are the lines frog fix reports, with the
indentation of that line in the answer; `tries` counts the repairs frog fix kept or undid (the C# box counts the
rewrites it graded); `repair.md` has a line naming the box, and says so when an answer is graded further from running
after the box than before, or when frog fix did not finish on an answer.

Run on the agents machine, 2026-12-19, with the C# frog running the harness and grading (the verdicts of the C#
grader, `parity_run.sh`):

```
$ cd Tools/FrogletEvals/flet
$ export FROG_EVALS_HOST=~/worktrees/froglet-evals/Tools/FrogCli/bin/Debug/net10.0/frog; frog=$FROG_EVALS_HOST
$ ./frog-evals run --model ../../../Examples/evals/repair/habits.json --conditions skill \
    --tasks strings-palindrome,collections-primes,lambdas-apply-compose,nullable-greeting --frog "$frog" --out /tmp/erp/readme/habits
$ ./frog-evals repair --run /tmp/erp/readme/habits --frog "$frog" --fix-frog /tmp/natfrog/frog-74359c53
# frog-evals: the repair box on a stored run

Run: `/tmp/erp/readme/habits`. Each attempt's first answer, as stored, through the box, graded again; no model was called.

The box: `frog fix` of `/tmp/natfrog/frog-74359c53` (FROG_REPO_ROOT `/home/agent/worktrees/evals-repair`), on a copy of each answer the grader places an error in, in a sandbox.

| Model | Condition | Attempts | Passed at round 1 (stored) | Passed after the box | Rescued by the box | Solved by the model within its rounds |
|---|---|---:|---:|---:|---:|---:|
| habits | skill | 4 | 0/4 (0 %) | 2/4 (50 %) | 2 | – |

## Rules

| Rule | Applications | Attempts rescued | Example: before | after |
|---|---:|---:|---|---|
| hint.FLET1103.a-function-type-is-written-in | 2 | 1 | `fun applyTwice(f: (Int) -> Int, x: Int): Int {` | `fun applyTwice(f: fun(Int): Int, x: Int): Int {` |
| hint.FLET1214.froglets-type-of-true-and-false | 2 | 1 | `fun isPrime(n: Int): Boolean {` | `fun isPrime(n: Int): Bool {` |
| hint.FLET1213.string-has-no-method-froglets-is | 1 | 0 | `String lower = text.toLowerCase()` | `String lower = text.toLower()` |

An attempt rescued with several rules counts for each of them.

## Still failing after the box

- habits / skill / nullable-greeting #1: fails when run, FLET2502 at line 9: Map does not contain key 'bob'. — `return book[name]`
- habits / skill / strings-palindrome #1: fails when run, FLET2503 at line 5: Type 'String' does not support indexing. — `String character = lower[i]` (after hint.FLET1214.froglets-type-of-true-and-false, hint.FLET1213.string-has-no-method-froglets-is)

Written: /tmp/erp/readme/habits-repair/repair.md
```

The C# box rescues all four. That box was `frog fix` without `--bytecode`, where `s[i]` on a String compiles. Since
2026-12-19 the box is `frog fix --bytecode` by default (`--fix-target`): the bytecode backend's compiler refuses `s[i]`
on a String, and an untyped lambda where a typed function is expected, and frog fix rewrites them; `map[k]` on a
missing key still compiles, fails only when the key is missing, and frog fix, which acts only on what the compiler
refuses, has nothing to repair there. Each rule of the C# box and its counterpart in frog fix, as `tests/repair/counterparts.tsv` gives
them and `repair_counterparts.sh` checks them:

| C# rule | frog fix | why |
| --- | --- | --- |
| `boolean-type`, `let-or-val`, `arrow-function-type`, `empty-list-assignment`, `lower-case-method`, `enum-class`, `enum-payload-labels`, `assignment-declares` | applied (certain), under `hint.FLET1214.froglets-type-of-true-and-false`, `hint.FLET1214.froglet-declares-a-variable-with-not`, `hint.FLET1103.a-function-type-is-written-in`, `hint.FLET1215.a-bare-is-a-here-is`, `hint.FLET1213.string-has-no-method-froglets-is`, `hint.FLET1103.froglet-has-no-an-enumeration-is`, `hint.FLET1103.an-cases-payloads-are-positional-in`, `hint.FLET1202.is-assigned-here-before-it-is` | the same rewrite |
| `list-literal-return` | proposed, not applied (`hint.FLET1217.this-list-literal-is-typed-and`, to check) | `as List<T>` is right only when every element has that type |
| `string-index` | applied (certain) with `--bytecode`, under `hint.FLET2503.one-character-is-a-one-letter` | the same rewrite, `s.substring(i, 1)`; without `--bytecode` `s[i]` compiles (LLVM and the web give the character) |
| `map-missing-key` | none | fails only when the key is missing, when the program runs |
| `untyped-block-lambda` | applied (certain) with `--bytecode`, under `hint.FLET2006.a-lambda-given-where-is-expected` | the typed header `fun(): T`; to check when the block does not end with a written `return` |

frog fix holds many rules the C# box lacks (another language's syntax: `fn`, `->`, `let mut`, `self`, `int`…): on a
stored froglet-core run of Haiku (`~/evals-out/20261216-haiku/froglet`, 100 attempts, `repair_core.sh`), after the
box C# / Froglet (`frog fix --bytecode`, 2026-12-19, HANDOVER-gaps-after-p3.md): bare 0 / 2, kotlin-diff 23 / 23,
skill 23 / 23, skill-check 23 / 22, of 25 each (without `--bytecode`: 22, 21 and 20). The C# box's one extra rescue
is `map-missing-key`; frog fix's two are Rust answers under `bare` (`fn … -> T` rewritten). 74 attempts get the same
rules (counterparts, each counted once: frog fix repairs one `s[i]` per application, the C# rule a whole line) and the
same outcome from both boxes; the other 26 differ only where a rule one box lacks acted (the 25 `bare` answers, which
frog fix rewrites and the C# box does not, and `map-missing-key`).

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
| `repair_counterparts.sh` | each row of `tests/repair/counterparts.tsv`: the C# rule's form (`tests/repair/forms/`) through frog fix: applied under the rule named, proposed only, or nothing to fix | 12 of 12 |
| `repair_example.sh` | `repair` on Examples/evals/repair (habits.json, run by this harness): the run and both repairs exit 0, the C# box rescues the 4, the run is unchanged, an `--out` inside it and a `--fix-frog` naming no file are refused; then `tests/repair/compare.sh`: the same attempts, per condition the same inputs, each attempt the same in both boxes or explained by a rule one box lacks | 13 of 13 |
| `repair_core.sh <run>` | the same comparison on a stored run of froglet-core, counts only (`~/evals-out/20261216-haiku/froglet`, 100 attempts: 74 the same, 26 explained, 0 unexplained) | 107 of 107 |

The `repair_*` tests need `jq`, and `FIX_FROG`, the Froglet-written frog whose `frog fix` is the box (`FIX_ROOT`, its
`FROG_REPO_ROOT`, defaults to this repository):

```bash
export FROG=~/worktrees/froglet-evals/Tools/FrogCli/bin/Debug/net10.0/frog
export CSHARP_EVALS=~/worktrees/froglet-evals/Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll
export FIX_FROG=/tmp/natfrog/frog-74359c53
bash tests/repair_counterparts.sh                                    # 2 s
bash tests/repair_example.sh                                         # 12 s
bash tests/repair_core.sh ~/evals-out/20261216-haiku/froglet         # 22 s
```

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
- **`repair`'s box is `frog fix`** of the Froglet-written frog, not the C# rules: other rule names, more rules (other
  languages' syntax), three C# rules it has no counterpart for and one it only proposes (section
  [repair](#repair)). It runs in `../grader/sandbox.sh`, so `repair` is Linux only.
- The `openai` profile kind ran once, on 2026-12-19, against the author's LAN model (Ollama behind an OpenAI-compatible proxy, no key): `Examples/evals/suite` under `once`, 3 calls in 70 s; the request, the token counts, the extraction and the grading all worked. No test calls a model.
- Runs at `--parallel N` finish in another order, so `results.jsonl` lines are in another order (as in C#).
