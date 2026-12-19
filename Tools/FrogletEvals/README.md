# frog-evals

How well does a language model write Froglet, and what helps it? `frog-evals` asks a model to solve small,
checked tasks under several **conditions** (what the model is told, whether it may try again with the compiler's
feedback), grades every answer, and reports figures that compare the conditions.

The figures steer language work:

- **Pass at round 1** under `bare` (no context): what a model writes from habit. The **histogram of diagnostic codes
  of failed first answers** says which mistakes are common, so which diagnostics deserve a mechanical fix or a
  better message.
- **`skill` and `kotlin-diff` against `bare`**: whether a context text pays for its tokens. `kotlin-diff` tests the
  hypothesis that "Froglet reads like Kotlin, here are the differences" teaches as much as the full skill text for a
  third of its length.
- **Solved within 3 rounds** under the `*-check` conditions, and `*-check-explain` against `*-check`: how far the
  compiler's diagnostics, and `frog explain`'s explanations, carry a model.
- **Tokens per solved task**: the price of a working feature. Against the `python-core` suite (the same prompts,
  graded in Python), it tests the claim that a feature costs fewer tokens in Froglet than in a language models
  already know.

The harness (`Core/`, `Models/`) knows nothing about Froglet: tasks, conditions and model profiles are data files,
and only a grader knows the language. `Grading/FrogletGrader.cs` grades Froglet with the MCP server's own engine
(`frog_verify_snippet`'s `ProgramRunner`): the candidate is compiled as a loose file and run on the VM with the
standard library alone, no file, network or native access, under an instruction budget.

## Commands

From the repository root, in PowerShell (outputs go to the temporary folder, never into the repository):

```powershell
dotnet build Tools/FrogletEvals/FrogletEvals.csproj --nologo -v q -m:4
$evals = "Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll"
dotnet $evals list
dotnet $evals verify
dotnet $evals prompt --task strings-score-line --condition kotlin-diff
dotnet $evals run --model reference --conditions "bare,skill-check" --out "$env:TEMP\frog-evals\reference"
dotnet $evals report --out "$env:TEMP\frog-evals\reference"
```

- `list` shows the tasks and conditions; `verify` checks the suite with no model (below); `prompt` prints exactly
  what a model reads.
- `run --model reference` answers every task with its reference solution: a free dry run of the whole pipeline,
  where every attempt passes at round 1.
- `run` writes `results.jsonl` (one line per attempt), `summary.md`, `summary.json` and, under `attempts/`, every
  reply, extracted file and feedback. Run the same command with the same `--out` to resume an interrupted run;
  Ctrl+C stops cleanly. `report` rewrites the summary from `results.jsonl`.
- Options: `--suite <folder>` (default: `froglet-core`), `--conditions "a,b"`, `--tasks "part,of,ids"`,
  `--trials N`, `--parallel N`. Quote comma lists in PowerShell, which otherwise splits them.

A real model (not run here: a local server needs a GPU, a provider costs money, and either is the owner's decision):

```text
ollama pull qwen2.5-coder:7b
dotnet $evals run --model local-ollama --trials 3
dotnet $evals run --model claude-opus-5-5 --conditions "bare,kotlin-diff,skill" --trials 3
```

## Reading the report

| Column | Meaning |
|---|---|
| Pass at round 1 | Share of attempts whose first answer passed. |
| 95 % range | The Wilson interval of that share: with 25 tasks, 60 % stands for roughly 41–77 %. Two conditions whose ranges overlap widely are not shown to differ. |
| Solved | Passed within the condition's rounds (equal to round 1 for one-round conditions). |
| Rounds when solved | Mean round of the passing answer. |
| Tokens per solved task | Every token spent under the condition, failures included, divided by the tasks solved. A dash when the model reports no token counts; characters are then shown. |

"How first answers fail" counts outcomes (does not compile, fails when run, does not end, wrong result) and the
diagnostic codes of failed first answers. "Pass at round 1 by category" shows where a model stumbles.

Models are not deterministic: use `--trials 3` or more for anything you will act on, and compare ranges, not
single figures. Attempts the model did not answer (an endpoint down, a timeout) are counted apart, never as
failures.

## A suite

```text
suites/froglet-core/
  suite.json              name, language, fences, extension, grader, system line, reply and retry formats
  conditions/<name>.json  description, context, maxRounds, feedback
  context/kotlin-diff.md  a context file a condition names
  tasks/<category>-<name>/
    prompt.md             what the model reads
    solution.flet         the reference answer, never shown
    driver.flet           hidden checks appended after the candidate; absent for a whole program
    wrong-*.flet          plausible wrong answers that must fail (an off-by-one, a missed edge case)
    task.json             optional: { "maxInstructions": N }
```

**Add a task**: a folder `tasks/<category>-<name>/` with the files above. The category (before the first `-`)
groups the report. Write the prompt in prose: name the functions and types the driver calls, describe parameter
and return types in words ("takes a list of integers and returns an integer"), never in the language's syntax, so
`bare` measures what the model knows; state exact output formats. Drivers must be deterministic and test edge
cases, several checks per task. Add a `wrong-*.flet` for the mistake the task is about. Run `verify`.

**What `verify` checks**: every reference passes; the next task's reference fails the task (a task that accepts
anything measures nothing); every `wrong*` file compiles and fails; every context a condition names exists.

**Add a condition**: a file in `conditions/`. `context` lists `@froglet-language` (the language section of
`frog ai skills`, as the grader provides it) or files of the suite; `feedback` is `none`, `diagnostics` or
`diagnosticsAndExplanations`; more than one round needs feedback.

**Add a model profile**: a file in `Models/`, beside the clients (or in `./models` where you run the tool, or a
path given to `--model`):

- `openai`: an OpenAI-compatible `/chat/completions` endpoint (Ollama, llama.cpp, LM Studio, vLLM).
  `Models/local-ollama.json` is an example; a key, when needed, is read from the environment variable `apiKeyEnv`
  names, never written in the file.
- `command`: any program, started without a shell, that reads the request (placeholders `{system}`, `{prompt}`,
  `{system_json}`, `{messages_json}`, `{model}`, `{max_tokens}` in its arguments and standard input) and prints the
  reply, as text or JSON (`reply`, `inputTokens`, `outputTokens` are dotted paths). `Models/claude-opus-5-5.json`
  pipes the conversation to Anthropic's `ant messages create` as a JSON body; `ant` is not installed on the machine
  this was written on, so that profile has never been run. It sets no temperature (current Claude models refuse
  one) and asks `ant` (`--transform`) for the reply's text block, since a thinking block comes first. `ant` replaces
  a string of the piped body that starts with `@` by the file it names, and round 2 sends the model's own reply
  back: the profile sets `leadingAtEscape` to `\@`, so a reply that starts with `@path` stays text and uploads
  nothing. Set it in any profile whose program reads `@` that way.
  `Models/claude-code-sonnet.json` calls Claude Code's non-interactive mode (`claude -p`) with every
  customization and tool turned off: a plain model call on the login of the installed Claude Code (a subscription's
  usage limits rather than API billing). One call was made with it on 2026-12-16 (Claude Code 2.1.335). Claude Code
  adds about 570 tokens of its own to every call, and reports cached tokens apart: `inputTokens` may join several
  paths with `+`. `errorFlag` names the field that says `true` when the program failed while exiting with code 0 (a
  usage limit): the attempt is recorded as not answered and tried again when the same `run` command is repeated.
- `scripted`: answers read from a folder (`<task>.md`, or `<task>/<round>.md`), for dry runs and tests
  (see `Examples/evals`).

**Add a grader**: implement `IGrader` (`Context(key)`, `Grade(task, candidate, explain)`) and name it in
`Program.cs`'s grader switch; or, with no C#, use the `command` grader below.

## Another language: the command grader and python-core

`"grader": "command"` with `"graderCommand": ["program", "arg", …]` grades with any program: the candidate is
written to a fresh temporary folder, the program started there without a shell, with `{candidate}`, `{task}`,
`{suite}` and `{work}` filled in. Exit code 0 passes, 2 means does not compile, 3 fails when run, 4 does not end,
anything else a wrong result; what it prints is the feedback, and each `code: X` line feeds the histogram. The
program may list alternatives, `py|python3`, tried in order until one starts.

`suites/python-core` holds the language-neutral tasks of `froglet-core` (same ids, byte-identical prompts; a test
enforces it), graded by `grade.py` (standard library only): candidate, marker and `driver.py` run in a child
Python with a 10-second limit, compared with what `solution.py` prints. Python is `py` (the Windows launcher) or
`python3` (Linux). The tasks that are about a Froglet construct (records and `with`, enum payloads, `Result` and
`?`, the built-in `Error`) stay Froglet-only.

**Sandboxing is then the grading program's job, and `grade.py` has none**: it runs model-written Python with your
rights. `frog-evals run` therefore refuses a command-graded suite with a real model unless you pass
`--allow-unsandboxed`; do that only inside a VM or a container. `reference` and `scripted` models are allowed.

```powershell
dotnet $evals verify --suite Tools/FrogletEvals/suites/python-core
dotnet $evals run --suite Tools/FrogletEvals/suites/python-core --model reference --conditions bare --out "$env:TEMP\frog-evals\python-reference"
dotnet $evals run --model reference --conditions bare --out "$env:TEMP\frog-evals\froglet-reference"
dotnet $evals compare --a "$env:TEMP\frog-evals\froglet-reference" --b "$env:TEMP\frog-evals\python-reference"
```

`compare` keeps the task ids present in both runs and prints, per suite, model and condition, the attempts, pass
at round 1 with its range, solved, and the cost per attempt and per solved task, in tokens, or in characters
(`chars`) when the model reported no tokens: never compare a token figure with a character figure.

## The repair box

A pass that fixes, with no model call, the mistakes a model makes from the habits of other languages (`s[i]` on a
String, `Boolean`, `(Int) -> Int` as a type, `map[k]` on a missing key…). `repair` replays a stored run through it:

```powershell
dotnet $evals repair --run "$env:TEMP\frog-evals\reference"
```

For each attempt it takes the first answer as stored (`attempts/<condition>/<task>/t<trial>-r1.flet`), runs the box,
grades the result, and prints per model and condition: attempts, passed at round 1 as stored, passed after the box,
rescued, and, for conditions with several rounds, what the model solved itself; then applications and rescues per
rule, and every attempt still failing with its first remaining diagnostic. It writes `repair.md`, `repair.jsonl` and
the changed answers (`candidates/`) to `<run>-repair` (or `--out`), and refuses an `--out` inside the run: it never
modifies `results.jsonl` or `attempts/`. Options: `--suite` (the run's suite; default `froglet-core`), `--rules`,
`--parallel N` (default 4). Example with a scripted model: `Examples/evals/README.md`.

**How it decides** (`Repair/RepairBox.cs`):

- It acts only on an error the grader reports with a line in the candidate: a compile error, or a run-time error. A
  candidate that passes, or prints a wrong result, is returned as it came, byte for byte; the box never reads the
  expected output.
- For each reported error in order, it tries the rules that answer its code and message: each place the rule's
  pattern matches on the reported line on its own, left to right, then all of them together. A rewrite is kept only
  when, graded again, that error (same code, same line) is gone, the outcome did not fall back (a file that ran does
  not stop compiling), and no new error appeared on a changed line; otherwise it is reverted. At most 60 rewrites are
  graded per candidate; every kept one is recorded (rule, line, before, after).

**The rules are data**: `Repair/froglet-rules.json`, beside the code that reads it. A rule gives the diagnostic it
answers (`code`, and `message`, a regular expression whose named groups `{msg:name}` can be used in `find` and
`replace`), `find` (a regular expression on the line), `replace` (one line), `scope` (`line` or `file`), the
`languages` that write the form, `why` the rewrite cannot change what the writer meant, and `examples` (model,
condition, task, line of a stored answer that showed the mistake). A rule is added only for a mistake seen in stored
answers.

**No guessing between languages.** A form is rewritten only when every language that writes it means the same, or
when the type checker separates the readings (`map[k]` → `map.get(k)`, which is `V?` and compiles only where the code
expects a missing value). Forms that compile under two readings with different results (`s.substring(a, b)`, `0..n`,
`"$x"`, `/` and `%` on Ints) are listed under `ambiguous`, with each language's reading and no rewrite; the file fails
to load if one of them carries a `find` or `replace`.

**In the harness written in Froglet** (`flet/`), `repair` writes the same files with the same columns, but its box is
`frog fix` of the Froglet-written frog, run on a copy of each answer inside `grader/sandbox.sh` (Linux): the C# rules
above are not used there. `flet/README.md`, section `repair`, gives the commands, their output, and which of these
rules `frog fix` holds (eight applied, one proposed, three it has no counterpart for).

## The grader written in Froglet

`grader/` grades the answers of a stored run again with the Froglet-written `frog` instead of the C# engine (P3.11,
run J2): the same inputs as a `run` left them (the suite, the run folder's `results.jsonl` and
`attempts/<condition>/<task>/t<trial>-r<round>.flet`), and a `results.jsonl` in the same format, outcomes named as
the C# harness names them. It is a Froglet program built natively by that `frog` (`main.flet`, `Json.flet`,
`Suite.flet`, `Grade.flet`); each answer, composed with its task's driver as the C# grader composes it, is compiled
by `frog build --bytecode`, then run by `gradervm` (`vm/GraderVm.flet`: FletVm, the Froglet-written machine, with
the standard module alone, the task's instruction budget and 64 Ki characters of output). Both steps run through
`sandbox.sh`, the only part that is not Froglet: `std.process` starts a program but cannot give it namespaces,
limits or an empty environment. It gives each step its own network namespace (no network), a mount namespace
where everything but the job folder is read-only (`/home` and `/root` hidden for the run), one task at most (no
other process), an empty environment, and bounds of time, memory and file size.

```bash
export FROG_REPO_ROOT=~/worktrees/ai-first-integrate   # the checkout the frog's runtime and Tools/FletVm come from
frog=/tmp/natfrog/frog-8060fcf0                        # the Froglet-written frog
bash Tools/FrogletEvals/grader/build.sh --frog $frog --out /tmp/grader-bin
/tmp/grader-bin/grader --suite $PWD/Tools/FrogletEvals/suites/froglet-core --run ~/evals-out/20261217-q1/froglet-core \
    --out /tmp/regraded --frog $frog --vm /tmp/grader-bin/gradervm --sandbox /tmp/grader-bin/sandbox.sh
bash Tools/FrogletEvals/grader/test_grader.sh --bin /tmp/grader-bin --frog $frog --work /tmp/grader-test \
    --evals Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll
bash Tools/FrogletEvals/scripts/j2.sh --bin /tmp/grader-bin --frog $frog --out /tmp/j2
```

Linux only (user and mount namespaces, `unshare`, `prlimit`); every path absolute, the binaries and the work folder
outside `/home`. An attempt's `solvedAtRound` is the first round that passes now, and later rounds are left out.
Codes of its own: `GRADERTIME` (stopped by the wall or CPU time), `GRADEROUTPUT` (a file past 8 MiB),
`GRADERCOMPILE` (the compiler failed without a code), `GRADERSTATUS<n>` (the machine died with status n). It differs
from the C# grader where the engines differ: a module the C# engine does not provide (`std.fs`, `std.process`…)
is FLET1725 there and FLETVM02 at run time here; a compile error lists the codes the Froglet-written compiler
reports, often fewer; there is no feedback text and no `explain`. `Tools/FrogletEvals/flet/` is the other port
(the whole harness, hosted on the C# `frog`); this one only grades, natively.

## Limits

- A real run costs money (a provider) or GPU time (a local model); 25 tasks × 8 conditions × 3 trials is 600
  attempts, up to three answers each.
- A pass is only as good as the checks. `verify` and the `wrong-*` files guard against tasks that accept anything,
  but a task can still miss a mistake no one thought of.
- Most models have seen little or no Froglet: that is the point of `bare`, which measures habits from other
  languages, not knowledge of Froglet.
- The grader compares printed lines: an answer that computes the right value but prints debugging output from
  its top-level code still passes (that output is ignored), and one that prints in a different format fails.
