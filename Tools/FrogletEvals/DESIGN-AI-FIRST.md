# Plan: Froglet that an AI writes well, on the surface and in depth

Measured on 2026-12-16, revised on 2026-12-17. Version 4 (section 14 gives the history). Status: draft for the
author. Nothing in it is built.

Figures come from `HANDOVER-froglet-evals.md` on this branch, or from the commands of appendix D. A sentence marked
*(guess)* or *(not measured)* is to be replaced by a measure. Aims and costs are this plan's proposals.

## 1. Aim

Froglet is finished when people adopt it because their AI writes it correctly and cheaply. The author's words
(2026-12-16, translated): the language should feed itself; a model should write it in one shot nearly everywhere,
with almost no re-reading cost and no more tokens than for Python; it should not take a very strong model; the last
layer of help would be a small local model that corrects code, on a laptop with 16 GB of RAM and no graphics card.

He also said: Froglet is not Kotlin with other names, it has its own rules and it changes; and repairing spellings
only treats the surface of the language: on everything else a model will be lost.

Two regimes, two aims:

- **Surface**: one file, the core of the language. Aim: right at the first answer.
- **Depth**: a real project: several files, packages, async, `pool`, actors, stores, plugins, the interface,
  native builds, permissions. No model knows these in advance. Aim: it finds out quickly and is never lost.

Where this plan falls short of his words, and says so:

- **"No more tokens than Python" is out of reach of this plan.** An attempt in Froglet costs 2.6 to 4.4 times an
  attempt in Python even when it passes (2.1): the cost is in what the model writes while it hesitates, not in the
  failures. Only trial 2.1 can say how far that falls. Parity can come only when models have learned Froglet from
  public code, which no step here can measure.
- **"One shot nearly everywhere"** has an aim on the surface only. In depth the aim is set after a first baseline.
- **The local corrector** is an experiment that must earn its place, not a promised layer.
- **"Feeds itself"** means here: each new error of an agent at work becomes a proposal that the author accepts or
  refuses in one line (0.2). Nothing changes the language by itself.

## 2. What is known

### 2.1 Surface: 100 single-file tasks

One run per figure, graded by the C# engine in its sandbox. "Box": 12 repair rules applied with no model call.

| | First answer passes | After the box | Python twin |
|---|---|---|---|
| Core, 25 tasks, one-line prompt only | Sonnet 4 %, Haiku 5.5 0 % | the same | 100 % |
| Core, with a text (`kotlin-diff` / `skill`) | Sonnet 76 / 64 %; Haiku 5.5 68 / 72 % | 100 / 100 %; 92 / 92 %, but the rules were written from these very answers | – |
| Exam, 15 tasks no rule was written from, both texts | Sonnet 22 of 30; Haiku 5.5 16 of 30 | 29 of 30; 28 of 30 | – |
| Wide, 60 tasks, Haiku 5.5, both texts | 58 of 120 | 82 of 120 | – |
| All 100 tasks, Haiku 4.5, both texts | 82 of 200 | 108 of 200 | 20 of 20 |

- When the compiler's messages go back to the model for up to three rounds, both models solve 88 % of the core
  tasks, at 4,535 (Sonnet) and 5,338 (Haiku 5.5) tokens per solved task.
- Tokens per solved task with one answer: Sonnet 2,554 and 4,345, Haiku 5.5 3,650 and 4,353; Python 1,094 and
  1,144: 2.3 to 4.0 times Python.
- **Where the cost is** (a calculation from those figures). Multiplying by the pass rate gives the tokens of one
  attempt, passed or not: 1,941 to 3,134 against 1,094 to 1,144. About 560 tokens of every call are Claude Code's
  own; without them an attempt costs 1,381 to 2,574 against 534 to 584: 2.6 to 4.4 times Python. So if every first
  answer passed, Froglet would still cost 2.6 to 4.4 times Python. The failures add the rest (3.4 to 6.5 in all).
- Output tokens per attempt: Sonnet 323 to 359 against 94 in Python; Haiku 5.5 611 to 1,053 against 123; Haiku 4.5
  4,939 and 7,360 on the wide suite against 629 (its core figures, 1,963 and 3,831, are in the run reports on the
  agents machine, not in the handover).
- The failures are few in kind: of the 40 attempts still failing after the box in the stored wide run, 29 are one
  of 11 habits, 2 are missing functions, 4 are inconsistencies of the language, 3 are the model's own mistakes and
  2 come from a defective task.

### 2.2 Depth: a first count in the logs of the author's agents

His coding agents have written real Froglet for months. Their session logs are on his PC: 1,128 files, 10.6 GB
(105 from Codex, 1,023 from Claude Code). Counted with the commands of appendix D, which take out only the lines
that match `error FLET…: `:

- 278 sessions contain a compiler error line; 21,642 lines; 336 different codes; 20 codes make 71 % of the lines.
- Counting each error once (same code, same first 64 characters of the message): 4,312 different errors. Names,
  members and types 46 %; classes 14 %; run time 11 %; the web backend 8 %; parsing 6 %; interface markup 3 %;
  modules 2 %. Counting lines instead, parsing is 33 %: a parse message names nothing and repeats word for word.
- **The first kind of error is a call to something that does not exist**: an unknown property (FLET1213, 430
  different errors), a class without that method (FLET1403, 285), an unknown function (FLET1204, 98), a type
  without that method (FLET1218, 96).
- Repeats: of 3,010 pairs of a session and a code, 519 show the code ten times or more. The codes that repeat most
  are the three parse errors (FLET1101, FLET1103, FLET1102: in 69, 57 and 53 sessions), then the unknown property
  (44) and a wrong argument type for a native function (FLET1216, 33).
- Two families of models: in the 41 Codex sessions and the 239 Claude Code sessions that have an error line, the
  same four codes lead.
- **Agents probe the language by trial.** Of 14,229 error lines that name their file, at least 1,365 are on
  throwaway files (`t.flet`, `p.flet`, `f2.flet`, `trial.flet`, `program.flet`), and 2,013 on interface files
  (`.fletx`). Most paths are relative (3,277 lines name only `main.flet`), so a path alone does not say whether a
  session builds an application or the compiler.
- Codes the small tasks cannot show: `try`, `catch`, `throw` not in the web build (FLETJS002, 424 lines); a module
  that cannot be read (FLET1302, 415); a `.fletx` file that does not declare its component (FLET2010, 256); a
  Future that failed and nobody awaited (FLET2032, 158); an extern declaration that does not match (FLET1856, 90).

What this count is not. A line is not a mistake: the same error is printed at each rebuild, the compiler's own
tests expect errors, and sessions quote errors when discussing them. A mistake that compiles leaves no line, and
neither does a feature the agent avoided. These agents are not a user's: they have the compiler's source, notes
and skills at hand, so what they hit is a lower bound of what a newcomer's agent would hit.

### 2.3 The tools written in Froglet

- The `frog` command exists in Froglet (`Tools/FrogCliSelfHost`), on branch `work/dec15-integration` on the forge,
  not on main.
- Checked on 2026-12-16 with the binary built from `feat/selfhost-cli` on 15 December: it accepts a program without
  a standard package and refuses `include std.math` (FLETSH04: the standard packages are served by 13 "generated
  module providers", C# code that produces Froglet source). **No program that uses a standard package compiles
  without C# today.** No change to the compiler or to `frog` reaches a user before that is lifted.
- Another agent compared the two compilers on 81 of the 100 reference programs (its report, not re-run): 77 give
  the same output, the other 4 hit this refusal. `split`, `s[i]`, the field default and the returned lambda fail on
  both.
- The usage examples (402, verified) cover the core and nine standard packages. They hold no plugin, no interface
  file, no file, JSON or network access: the sandbox that verifies them refuses those. They are blind where depth
  lives.

### 2.4 Not known

- Whether another text makes a model hesitate less (trial 2.1). The token cost depends on it.
- Where a newcomer's agent is lost in a project, and what it costs.
- The size of the work on the standard packages.
- Anything measured on purpose with a model that is not Claude.

## 3. Rules of the plan

- R1. **Froglet stays Froglet.** The author keeps a list of what is never aligned with another language. Until he
  writes it, the default is the strictest one: no step changes what valid Froglet means.
- R2. **A repair never touches valid Froglet, and a compile follows every repair.**
- R3. **One dialect.** `frog check`, `run`, `build` and `test` accept canonical Froglet only, always. Repairing is
  an explicit command, `frog fix`: it repairs a foreign word inside a Froglet program, rewrites the file and prints
  what it changed. A file that needs more than a few repairs is refused as not being Froglet.
- R4. **Measure before building.** Every step has an output, a result that stops it, and a cost named before. A
  step that passes twice its named cost stops and reports.
- R5. **Judges are private and feed nothing.** They feed no rule, no example and no text, and are left out of
  everything published. The final judges are used only at checkpoints; decisions inside a track use the
  development judges. A fifth of the final judges is replaced each year.
- R6. **Any change to the language or its library, an addition included, needs evidence and the author's yes.**
  Evidence is one of: ten sessions in the logs, two of them from the smaller family of models; or five stored
  first answers from two models. A new name follows Froglet's own naming, not another language's.
- R7. **A repair rule has the entry bar of R6, and an exit**: a rule that nothing uses for twelve months, among
  answers and sessions that did not serve to write it, is removed.
- R8. **No C#. A run that calls a hosted model needs the author's yes with its size. Nothing is scheduled.**
- R9. **Only verified code is published**: it compiles and gives its stated output on the reference compiler, and
  it is verified again when the reference changes. The author's own programs come first; machine-written examples
  are marked as such. The author approves the list of folders, not each file.
- R10. **The logs are the author's private data.** They are read only on his machines, by scripts and by his own
  agents. Counts and codes may go into the repository; no excerpt of a session does, and nothing from a log is
  published.
- R11. **One reference compiler per comparison.** A before and an after are graded by the same compiler. Today the
  reference is the C# engine and the language does not change. When track S reaches parity the reference becomes
  the Froglet-written compiler: stored answers are replayed on it, agent trials are run again on it, and those are
  the new baselines. Language changes land only after that switch.
- R12. **Runs are pinned.** Each run records the exact model id and the version of the agent tool, and measures
  that tool's fixed share again.
- R13. **The plan is not the product.** After this version it changes only when a stop rule fires or the author
  decides. A checkpoint amends it by a page at most, and every checkpoint hands the author something he can use.

## 4. Sorting a failure

| Kind | What it is | Example | Remedy |
|---|---|---|---|
| A. Spelling | Right idea, another language's name for something Froglet has | `.size`, `Boolean`, `val` | A certain repair in `frog fix` |
| B. Gap | Something every language has and Froglet lacks | `split`, `insert` | Add it, under R6 |
| C. Trap | Compiles, or fails only when running, and means something else | `0..n`, `substring(a, b)`, `s[i]` | A decision on the language |
| D. Own construct | Froglet writes it its own way | `match`, `record … with`, `init` | Teach: text, example, message |
| E. Unknown feature | The model does not know it exists: it invents a name or avoids the feature | `pool`, a store, a plugin | Lookup, scaffold, a hint that names it |
| F. Rule misread | The rule of a deep feature is broken | a Future nobody awaits, a permission | The compiler refuses and states the rule |
| G. Project mechanics | Files, modules, manifests, build | a module that cannot be read | Scaffold, `frog doctor`, message with the fix |
| H. Backend gap | Valid Froglet that one backend refuses | `try` in the web build | Close the gap, or refuse it when compiling |
| I. The model's mistake | Wrong logic or design, shown by a wrong result with none of the forms above | | Ordinary feedback |

Order of the questions, first yes wins:

1. Valid Froglet that means something else than in the language it comes from? **C.** No tool may touch it.
2. Valid Froglet that one backend refuses? **H.**
3. Refused, and Froglet has the same thing under exactly one other text? **A.** Froglet never gets a second name
   for what it has. A repair that needs a type or a scope lives in the compiler.
4. A name for something Froglet lacks, with one meaning in every major language? **B.**
5. A construct or feature of Froglet's own? **D** if written wrongly, **E** if unknown, **F** if its rule is broken.
6. About files, modules or the build? **G.**
7. A wrong result with none of the above in the text? **I.** Anything else is **unsorted**, and counted as such.

Kind E leaves no error when the model avoids the feature. It is seen only by checking whether a solution used the
feature its task called for (measure D5), and reached only by a hint that recognises the hand-written equivalent.

## 5. The work

Costs are in agent sessions *(guesses)*; R4's rule of twice applies.

### Track 0: evidence. No model call. Starts today.

**0.1 Sort the stored answers.** 490 answers are stored outside the exam. A script gives a kind to each failing
one whose first diagnostic decides it; an agent sorts the rest; what stays unclear, 20 cases at most, goes to the
author.
- Output: counts per kind and per form; from them, the share of failures that only a repair can remove (kind A)
  and the share that the language or the teaching must remove. These set the aims of S1a and S1b.
- Stops the plan if more than a fifth of the failures are unsorted: section 4 is rewritten first.
- Cost: 2 sessions.

**0.2 Harvest the logs.** A script, run again by the author's command at each checkpoint.
- A *round* is one command of an agent that compiles or runs Froglet and whose result holds an error line. An
  *episode* is a run of rounds on the same file in one session. It is *closed* by such a command with no error
  line for that file, and *unclosed* if the session ends first: an unclosed episode is counted as lost. A session
  is *application work* or *compiler work* by its working folder and its commands, not by the path of the file.
- Output 1, the map: per area, the episodes of application work, their rounds, their codes, the unclosed ones, and
  the throwaway files written to probe the language.
- Output 2, the queue: one line per group of errors new since the last harvest (same code, same shape of
  message), with its count and its kind when the code decides it, and where possible a candidate that the script
  has verified by compiling: the nearest real member for an unknown one, an example that shows the Froglet way.
  The author accepts or refuses each line. An accepted line becomes an example, a repair, a message or a test.
  This queue is how the language feeds on real work.
- The 30 longest and the 30 unclosed episodes of application work are read by an agent on the author's PC (R10).
- Stops: if fewer than 100 episodes of application work exist, the logs cannot carry the map; the depth tasks then
  do it alone.
- Cost: 5 sessions the first time.

**0.3 Size the standard packages.** List the 13 providers; print the Froglet source each generates (running the
existing host is not editing it); list the native functions each needs and which the Froglet VM and the C runtime
already have.
- Output: one table and an estimate per package, and the printed sources, which also feed 1.2.
- Cost: 1 session.

**0.4 Write the judges.** Writers are fresh agents whose brief holds no rule and who read no stored answer.
- Surface: a blind suite of 60 tasks, the final judge. The exam and replays of the stored answers are the
  development judges.
- Depth: 12 development tasks now, in areas fixed here and not by 0.2: several files; a package; an async
  pipeline; `pool`; actors; a store with a plugin; a `.fletx` screen; an extern function; a permission; file and
  JSON access; the web backend; a module that exports to another. Each is a starting project, a statement, tests,
  a reference solution that passes, a wrong one that fails, and the feature a good solution uses (for D5). Twelve
  final tasks are written before checkpoint 3 by other writers.
- An area whose reference cannot be made to pass in two sessions is not dropped in silence: it is counted in D0
  and becomes the first item of track 3 for that area.
- Cost: 3 sessions for the surface suite, 12 for the first depth tasks.

**0.5 The depth driver.** A shell script for the agents machine. It copies a task's project to a scratch folder,
runs a tool-using agent there with the statement, in an empty setting with no notes of the author's, runs the
task's tests, and records the tokens the agent reports and the rounds of its transcript. It changes nothing in the
C# harness. It is first tried with a scripted agent that copies the reference solution.
- Stops: if the agent cannot be confined to the scratch folder, no depth trial is run.
- Cost: 2 sessions.

### Track 1: what an agent can use now. No compiler change, so it does not wait for anything.

**1.1 A Froglet-first text.** Today's short text opens with "Froglet reads like Kotlin. Only the differences". The
new one presents Froglet's own constructs and rules first and names no other language. Two forms are written: as
rules, and as examples to copy. Each line is tied to a verified example.
- Judged by trial 2.1 against today's text. The author picks; by default the Froglet-first form wins unless it
  loses by more than the noise.

**1.2 The lookup pack.** Files an agent can search with the tools it already has: an index of the verified
examples by keyword; one page per type and per standard package with its real members and signatures, generated
from the compiler's own facts and from the sources 0.3 prints; a page per deep area that names the feature and
when to use it.

**1.3 Deep examples.** Small runnable projects for the areas the usage examples cannot cover, cut from the
repository's own working programs and verified outside the sandbox, on the agents machine. Three per area to
start. Marked as the author's code or as machine-written (R9).

**1.4 How an agent finds them.** A dozen lines for a project's instruction file, written on request: where the
pack is and how to search it.

- Judged by trial 2.2 (surface) and trial 2.4 (depth), with and without the pack.
- Stops: if the pack moves neither the pass rate on the development judges nor D1 to D5, it is not grown; the
  examples stay, the rest is dropped.
- Cost: 2 sessions for 1.1, 3 for 1.2, 6 for 1.3, 1 for 1.4.

### Track 2: trials. Each needs the author's yes. Haiku 5.5 unless said: the weak model is the target.

| Trial | Question | Size, one run | Decides |
|---|---|---|---|
| 2.1 | Three texts on the 100 stored tasks: today's, Froglet-first as rules, Froglet-first as examples. Output tokens and pass rate of each | 300 calls | The default text; whether the token cost can fall at all |
| 2.2 | Examples from the pack, fetched by keyword and added to the prompt | 150 calls | Whether lookup helps on the surface |
| 2.3 | Do the same habits appear with another family? | free from the logs | R6 |
| 2.4 | A tool-using agent on the depth tasks, without and with the pack. Two tasks first, to measure what a task costs; the rest is asked with that figure | 2 tasks, then 22 runs | The depth baseline, its aim, the worth of track 1 |
| 2.5 | For the five heaviest codes: the model's next answer after today's message and after the new one | about 100 calls | Whether a message is worth porting (4.1) |

One run of 2.1 and 2.2 is 450 calls. The cost of 2.4 is not known and is measured before it is asked. An
exploratory trial runs once; a figure that goes into a public claim needs three runs.

### Track S: the standard packages served from Froglet. The critical path of everything in the compiler.

- S.1 is 0.3. S.2: one package at a time, the most used first, each tested by the usage examples that import it.
- Done when the 100 reference programs and the 402 examples give the same output on the Froglet-written `frog` as
  on the C# engine, at the same commit. Then the reference switches (R11): **checkpoint 2**. The published
  examples are verified again, and trial 2.4 is run again.
- Stops: the author sets a ceiling after 0.3. If the first two packages cost more than twice their estimate, the
  work stops; tracks 0, 1 and P go on without it.

### Track P: publication

- P.1 The author decides what is public and where.
- P.2 One command rebuilds the public copy from the repository. It leaves out every judge (R5), everything
  unverified (R9), and every example that uses a form of appendix A not yet decided: what is published is what
  the next models will learn, traps included.
- Why early: models only know what was public before their training ended *(guess: 6 to 18 months of delay)*.
- Stops: nothing is published while decision 2 is open. Cost: 2 sessions.

### Track 3: the language. The author's decisions; lands after checkpoint 2.

Order of preference for each trap, so that Froglet stays itself: first move a failure from run time to compile
time, which changes no meaning; then give two names that cannot be confused; only last change what a text means.

- 3.1 The list of R1. 3.2 The traps of appendix A, with their counts from 0.1 and 0.2. 3.3 The gaps of appendix B,
  each under R6.
- 3.4 Backend gaps: a table built by tests of what each backend accepts; each gap closed, or refused when
  compiling with the backend named.
- 3.5 Deep rules checked only when running (kind F) become compile-time refusals where possible.
- 3.6 The areas 0.4 could not write a passing reference for.
- Every change of existing behaviour ships with a formatter rule that moves existing code with the same meaning,
  and the compiler written in Froglet must compile itself to the same result before and after.
- Stops: a change whose formatter rule cannot move the repository's own Froglet without a failing test is not made.

### Track 4: `frog` for agents, in `Tools/FrogCliSelfHost`. After checkpoint 2.

- 4.1 **Messages.** An unknown member lists the nearest real members with signatures, five at most. A foreign
  construct names Froglet's and shows two lines. A deep rule is stated. `--format agent` prints one line per
  diagnostic. Order: the codes that weigh most in 0.2. Judged by trial 2.5, then by D1 and D3.
- 4.2 **Hints for kind E.** A lint that recognises the hand-written equivalent of a deep feature and names the
  feature. Judged by D5.
- 4.3 **Lookup as commands.** `frog example`, `frog doc` and `frog brief` over the pack of track 1.
- 4.4 **Scaffolds.** `frog new --template <area>`, from the deep examples of 1.3.
- 4.5 **`frog fix`** (R3): the box ported to Froglet, plus repairs attached to diagnostics with a level. It applies
  the `certain` ones, rewrites the file, compiles, and prints one line per repair. `to check` fixes are only
  printed. `frog check` prints the fix it knows for each error.
- Stops, per item: after its first five codes, hints or templates, an item that does not move its own measure on
  the development judges is not continued.

### Track 5: two experiments

- 5.1 **The local corrector.** A trial with an existing open model, no training, on what still fails after track
  4, on the surface and in depth. It continues only if it lowers the hosted tokens per solved task, or the rounds
  per depth task, by a tenth or more, within 2 GB of memory and 5 seconds per correction on the author's laptop.
  Sizes: appendix C.
- 5.2 **A loop that generates programs.** One round by hand. It continues only if it gives the author at least
  five proposals he accepts that the harvest of real work (0.2) had not already given.

## 6. Order, and what the author holds at each checkpoint

| Phase | Work | The author then holds |
|---|---|---|
| 1, now | Tracks 0 and 1; trials 2.1, 2.2 and the two first tasks of 2.4 if he says yes | **Checkpoint 1**: the table of failures; the map of his agents' real work and a first queue of proposals; the size of the standard packages work; the judges; a Froglet-first text and a lookup pack that his own agents can use the same day |
| 2 | Track S; track P; the rest of 2.4; track 3 decided; deep examples grown | **Checkpoint 2**: every program compiles without C#; baselines on the reference compiler; a public corpus |
| 3 | Tracks 3 and 4 | **Checkpoint 3**: the language changes and `frog` for agents, judged on the final judges |
| 4, if earned | Track 5 | – |

If S proves too large, phases 1 and the publication still stand: they need no change to the compiler.

## 7. Measures

Surface. The final judge is the blind suite: 60 tasks, three runs, 180 attempts, which tells 95 % from 90 % but
not from 93 %. A first answer is one call to the model.

| | Measure | Today | Aim |
|---|---|---|---|
| S1a | First answer passes as written, Haiku 5.5 | 16 of 30 on the exam; 58 of 120 on wide | Set at checkpoint 1 from 0.1: everything that is not kind A |
| S1b | First answer passes after `frog fix` | 28 of 30 on the exam; 82 of 120 on wide (with the box) | 171 of 180 |
| S1c | S1b minus S1a: what only a repair rescues | 12 of 30; 24 of 120 | Must not grow from one checkpoint to the next |
| S2 | S1b for Haiku 4.5 | 108 of 200 (with the box) | 162 of 180 |
| S3 | Tokens of one attempt over Python's, without the agent tool's fixed share | 2.6 to 4.4 | No aim before trial 2.1 |
| S4 | Programs that compile and give a wrong result | not counted | counted, then near Python's |

Depth, with the driver of 0.5 and a weak model. Aims are set after trial 2.4.

| | Measure |
|---|---|
| D0 | Areas that have a task whose reference passes, of the twelve |
| D1 | Rounds of check until the tests pass |
| D2 | Tokens until the tests pass |
| D3 | Lost episodes: three failing rounds in a row on the same code, or a task abandoned |
| D4 | Lookups made, and the tokens they returned |
| D5 | Tasks solved with the feature the task called for |

Health, at every checkpoint.

| | Measure | Bound |
|---|---|---|
| H1 | Passes turned into fails by a repair, over all stored answers and all valid Froglet in the repository | 0 |
| H2 | Repair rules: how many, and uses of each (R7) | each rule earns its place |
| H3 | Changes of meaning, and additions to the library, without R6's evidence and the author's yes | 0 |
| H4 | Hosted-model calls and tokens spent, per step | named before, counted after |
| H5 | Open decisions past the step they block | 0 |
| H6 | Sessions spent on this plan after version 4 | 1 per checkpoint |

## 8. Decisions for the author

| # | Decision | Blocks | If no answer |
|---|---|---|---|
| 1 | Is serving the standard packages from Froglet part of this plan, and with what ceiling? | Tracks S, 3, 4 | Asked again with 0.3's estimate; tracks 0, 1 and P go on |
| 2 | What is public, and where? | Track P | Nothing is published |
| 3 | What Froglet never aligns (R1) | Track 3 | No text changes meaning; only compile-time refusals, and additions and repairs under R6 |
| 4 | Which trials, and when | Track 2 | None runs; track 1 is then judged by replays alone |
| 5 | The traps of appendix A | 3.2 | Each failure moves to compile time; nothing else changes |
| 6 | The lines of the harvest's queue | What 0.2 feeds | A line not answered stays a proposal |
| 7 | The machine for open models | Track 5 | Track 5 does not start |
| 8 | When the Froglet-written `frog` replaces the C# one for users | Tracks 3 and 4 reaching users | At checkpoint 2 |

## 9. Drifts, and what guards against each

| Drift | Guard | Signal |
|---|---|---|
| Froglet becomes another language through small yeses, in meaning or in vocabulary | R1, R6 on additions too; track 3's order of preference | H3 |
| Froglet is taught as a delta of Kotlin for good | 1.1 and trial 2.1 | today's text still the default after checkpoint 1 without a measure that justifies it |
| Two dialects | R3: no forgiving mode | a file that `frog check` refuses after `frog fix` |
| Repairs replace knowledge | S1c | S1c grows |
| The score is optimised, not the use | R5; depth measures; a weak model as the target | S1b rises while D1 to D5 do not move |
| The judges become a development set | R5: final judges only at checkpoints | a decision inside a track that cites a final judge |
| The judges leak into training data | R5: private, unpublished, a fifth replaced each year | a model that passes a judge and fails its replacement |
| Rules pile up and one misfires | R2, R7 | H1 above 0; H2 growing |
| The series breaks silently | R12 | a run without a model id |
| Two compilers drift apart | R11 | a comparison graded by two compilers |
| The author's agents are taken for users | 0.5: an empty setting; 2.2's caveat | an aim justified by the logs alone |
| The public corpus teaches machine style | R9: the author's programs first, machine-written marked | – |
| The plan becomes the product | R13 | H6 |
| The tooling becomes the product | Track 1 ships first; stop rules on tracks 4 and 5 | – |
| Calls multiply | R8, H4 | H4 above what was named |
| The logs leak | R10 | an excerpt in the repository |
| Decisions pile up | Section 8: each has a default | H5 |

## 10. Limits, even if all of it works

- A model cannot know what it has never seen. In depth it must look things up, which costs tokens; the fair
  comparison there is an unfamiliar library in Python, and this plan does not run it.
- No repair guarantees what a program means. Tasks graded by their output cannot see wrong code beyond their tests.
- Only Claude is measured on purpose. The logs come from privileged agents, not from a user's.
- The judges are sent to a hosted provider at every run; replacing a fifth each year limits the harm, no more.
- One person decides and reviews: the plan moves at the speed of his answers.
- Each generation of models brings other habits; an aim tied to one model ages with it.
- Nothing here measures adoption.

## 11. Not verified

- The comparison of the two compilers: another agent's report, on 81 programs.
- Whether the language can add a method to an existing type from source.
- Every figure of appendix C, and the licences of the candidate models.
- Section 2.2 beyond its counts; the share of application work in the logs; that the names of the throwaway files
  mean what they seem to.
- That an agent can be confined to a folder on the agents machine (0.5).
- Every cost of section 5.

## 12. Left to the builder

The format of a repair and of an alias annotation; how `frog` talks to a local model; the fence around
model-written Froglet when the Froglet-written compiler grades; the exact pages of the lookup pack; the scripts of
0.1, 0.2 and 0.5.

## 13. What can start tomorrow

0.1, 0.3 and 0.5 as written. 0.2, its script first. Both halves of 0.4. 1.1, and 1.2 as soon as 0.3 has printed
the sources. Nothing here needs a decision or a model call.

## 14. History

- **Version 1** (18adf25d): five kinds of failure, one layer each, a local corrector, a loop. A builder's reading
  found nine open questions, seven wrong figures and four contradictions.
- **The author's objections**: no translation from Kotlin; Froglet has its own rules and changes; version 1 only
  treats the surface.
- **Self-review** (336be2bf): ten weak points, among them a token ratio flattered by a fixed share, an aim resting
  on a guess, small samples, the standard packages blocking everything, a corrector that may not pay.
- **Version 2** (f9b45819): two regimes; a first count of the agents' logs; nine kinds of failure; rules against
  the drifts; tracks with stop rules; the corrector and the loop demoted to experiments.
- **Review 1** would not start it as written. Kept: a driver for depth; the privacy rule made consistent; traps
  kept out of what is published; `frog fix` as a command instead of a mode; one reference compiler per comparison;
  stop rules, costs and defaults everywhere; eight figures corrected. Not kept: retiring the exam; a script-only
  reading of the logs.
- **Version 3** (aeb95271).
- **Review 2**, a pre-mortem by a language designer: the author would wait months for anything usable, because
  all of it sat behind the standard packages; depth would stay unmeasured, the hard areas dropping out first;
  episodes an agent gave up were not counted; several stop rules could never fire; the examples are blind in depth;
  an avoided feature leaves no error; "feeds itself" was only said; additions could drift the vocabulary towards
  Kotlin; the short text frames Froglet as a delta of Kotlin; the token aim was plainly out of reach; the plan
  itself was becoming the product. Kept: all of these (track 1, D0 and D5, unclosed episodes, the queue of 0.2,
  R6 on additions, 1.1, S3 without an aim and the arithmetic of 2.1, S1c, final and development judges, R13,
  costs raised). Not kept: dropping `frog fix` as a translation from Kotlin: the author asked for the box himself,
  and R3 bounds it to a foreign word inside a Froglet program.
- **Version 4**: this one.

## Appendix A. Traps and inconsistencies

Options are listed in the order of preference of track 3. "Lines" are error lines in the logs (2.2).

| # | Today | Seen | Options |
|---|---|---|---|
| T1 | `s[i]` on a String fails at run time (FLET2503) | The most frequent failure on the small tasks; 33 lines | Refuse it when compiling, with the fix; or make it work |
| T2 | `0..n` excludes `n`; Kotlin includes it, Rust excludes it | In the short text | Keep and teach; or add `..<` and `..=` and refuse a bare `..` |
| T3 | `substring(start, length)`; Kotlin, Java, JavaScript take `(start, end)` | In the short text; FLET3002, 97 lines | Keep and teach; or two names that cannot be confused |
| T4 | `"$x"` prints `$x`; Froglet interpolates `"${x}"` | In the short text | A warning when `$name` matches a name in scope |
| T5 | `map[k]` fails at run time on a missing key (FLET2502) | 4 (Sonnet); 35 lines | Keep; or refuse when the key cannot be proved present; or return `V?` |
| T6 | `"n=" + n` with a `var` fails at run time (FLET2001) | Writers' reports; 42 lines | Refuse it when compiling, with `str(n)`; or accept `String + anything` |
| T7 | An untyped lambda where `fun(Int): Int` is expected fails at run time (FLET2005, FLET2006) | 1 (Sonnet); 261 lines | Refuse it when compiling; or infer the parameter types |
| T8 | `xs = []` fails on a typed local; a field default wants `= []` and refuses `List<Int>()` (FLET1405) | 3 and 1; FLET1215 767 lines, FLET1405 272 | One rule for both places |
| T9 | A field needs `this.`; Kotlin and Java take the bare name | 2; it made a box rule misfire | A certain repair to `this.name` when the name is a field and no local has it; or accept the bare name |
| T10 | A Float prints without `.0` | In the short text | Keep and teach; or change printed output |

## Appendix B. What the writers of the examples looked for and did not find

Measured on the C# engine, to be measured again on the reference compiler. Each is a candidate under R6, to be
named in Froglet's own way. String: `split`, `lastIndexOf`, `trimStart`, `padStart`, `repeat`, `compareTo`, parsing
a number, a loop over characters. List: `insert`, `remove(value)`, `sorted`, `reversed`, `first`, `sortBy`,
`addAll`, `+`, `removeLast`. Map: `keys`, `values`, `getOrDefault`. Set: `union`, building from a list. Reported
as missing features, each to be checked: generic classes, methods in enums and records, match guards, tuples,
varargs, default methods in interfaces.

## Appendix C. The local corrector: sizes and machine

It receives the lines a diagnostic points at, the diagnostic, and the members of the type involved (about 200
tokens), and returns those lines corrected (about 60). The compiler judges several candidates and keeps the first
that passes. Its correction is written to the file and shown as a diff. `frog` works without it.

| | Small specialised model | Small code model, adjusted |
|---|---|---|
| Parameters | 60 to 220 million | 0.5 to 1.5 billion |
| On disk | 60 to 250 MB *(guess)* | about 0.5 to 1.1 GB |
| Memory | under 1 GB *(guess)* | about 1.5 to 2 GB |
| Without a graphics card | under a second *(guess)* | a few seconds: 10 to 16 tokens a second reported on an i5 with 16 GB |

Sources, none measured here: [Break-It-Fix-It](https://arxiv.org/abs/2106.06600v2) (a corrector trained with the
compiler as judge repaired 90.5 % of Python syntax errors and 71.7 % of C compile errors);
[RAP-Gen](https://arxiv.org/pdf/2309.06057) (220 million parameters matched 770 million on fixing code);
[a test on an i5 without a graphics card](https://dev.to/ymir/how-i-tested-5-small-llms-on-a-weak-pc-intel-i5-no-gpu-and-found-a-winner-55cm);
[a guide to models under 3 billion parameters](https://insiderllm.com/guides/best-models-under-3b-parameters/).

## Appendix D. The commands behind section 2.2

Run in Git Bash on the author's PC, from his home folder. They print counts and error lines, never a session.

```bash
find .codex/sessions .claude/projects -name '*.jsonl' | wc -l
find .codex/sessions .claude/projects -name '*.jsonl' -print0 \
  | xargs -0 grep -o -h -E 'error FLET[A-Z]*[0-9]{2,4}: [^\\"]{0,64}' > "$TEMP/flet-errors.txt"
find .codex/sessions .claude/projects -name '*.jsonl' -print0 \
  | xargs -0 grep -o -H -E 'error FLET[A-Z]*[0-9]{2,4}:' > "$TEMP/flet-by-session-raw.txt"
find .codex/sessions .claude/projects -name '*.jsonl' -print0 \
  | xargs -0 grep -o -h -E 'error FLET[A-Z]*[0-9]{2,4}: [^>]{0,220}--> [^ ]{0,220}\.fletx?' > "$TEMP/flet-paths.txt"
```

The first file gives the lines, the codes, the families and, after `sort -u`, the different errors. The second
gives, per session, how many times each code appears, and the split between Codex and Claude Code by its path. The
third gives the file each error names; it misses the errors whose message holds a `>`.
