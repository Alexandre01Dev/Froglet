# Plan: Froglet that an AI writes well, on the surface and in depth

Measured on 2026-12-16, revised on 2026-12-17. Version 3 (section 14 gives the history). Status: draft for the
author. Nothing in it is built.

Figures come from `HANDOVER-froglet-evals.md` on this branch, or from the commands of appendix D. A sentence marked
*(guess)* or *(not measured)* is to be replaced by a measure. The aims are this plan's proposals, not measures.

## 1. Aim

Froglet is finished when people adopt it because their AI writes it correctly and cheaply. The author's words
(2026-12-16, translated): the language should feed itself; a model should write it in one shot nearly everywhere,
with almost no re-reading cost and no more tokens than for Python; it should not take a very strong model; the last
layer of help would be a small local model that corrects code, on a laptop with 16 GB of RAM and no graphics card.

He also said: Froglet is not Kotlin with other names, it has its own rules and it changes; and repairing spellings
only treats the surface of the language: on everything else a model will be lost.

Two regimes, two aims:

- **Surface**: one file, the core of the language. Aim: right at the first answer, at a cost near Python's.
- **Depth**: a real project: several files, packages, async, `pool`, actors, stores, plugins, the interface,
  native builds, permissions. No model knows these in advance. Aim: it finds out quickly and is never lost.

Where this plan falls short of his words, and says so:

- **"No more tokens than Python"** becomes 1.2 times Python (S3). A text remains, and typed code is longer. Parity
  can only come when models have learned Froglet from public code (track 1), which this plan cannot measure.
- **"One shot nearly everywhere"** has an aim on the surface only. In depth there is no figure yet: the aim is set
  after the first baseline (trial 2.4), as a number of rounds.
- **The local corrector** is an experiment that must earn its place (5.1), not a promised layer.
- **"Feeds itself"** is done first with what already exists: the logs of his agents' real work, read again at each
  checkpoint (0.2). A loop that generates programs is an experiment (5.2).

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
  1,144. That is 2.3 to 4.0 times Python.
- About 560 tokens of every call are Claude Code's own. Removing 560 times the attempts per solved task from both
  sides (a calculation, not a measure) gives about 3.4 to 6.5 times Python.
- Output tokens per attempt: Sonnet 323 to 359 against 94 in Python; Haiku 5.5 611 to 1,053 against 123; Haiku 4.5
  4,939 and 7,360 on the wide suite against 629 (its core figures, 1,963 and 3,831, are in the run reports on the
  agents machine, not in the handover).
- The failures are few in kind: of the 40 attempts still failing after the box in the stored wide run, 29 are one
  of 11 habits, 2 are missing functions, 4 are inconsistencies of the language, 3 are the model's own mistakes and
  2 come from a defective task.

### 2.2 Depth: a first count in the logs of the author's agents

His coding agents have written real Froglet for months. Their session logs are on his PC: 1,128 files, 10.6 GB
(105 from Codex, 1,023 from Claude Code). Counted on 2026-12-16 with the commands of appendix D, which take out
only the lines that match `error FLET…: `:

- 278 sessions contain a compiler error line; 21,642 lines; 336 different codes; 20 codes make 71 % of the lines.
- Counting lines: names, members and types (FLET12xx) 35 %; parsing (11xx) 33 %; classes (14xx) 8 %; run time
  (20xx) 6 %; the web backend (FLETJS) 4 %; modules (13xx) 3 %; the interface markup (19xx) 2 %.
- Counting each error once (same code, same first 64 characters of the message): 4,312 different errors. Names,
  members and types 46 %; classes 14 %; run time 11 %; the web backend 8 %; parsing 6 %; interface markup 3 %;
  modules 2 %. The two counts disagree on parsing because a parse message names nothing and repeats word for word.
- In both counts the first kind of error is a call to something that does not exist: an unknown property
  (FLET1213, 430 different errors), a class without that method (FLET1403, 285), an unknown function (FLET1204,
  98), a type without that method (FLET1218, 96).
- Repeats: of 3,010 pairs of a session and a code, 519 show the code ten times or more. The codes that repeat most
  are the three parse errors (FLET1101, FLET1103, FLET1102: in 69, 57 and 53 sessions), then the unknown property
  (44) and a wrong argument type for a native function (FLET1216, 33).
- Two families of models: in the 41 Codex sessions and in the 239 Claude Code sessions that have an error line,
  the same four codes lead (the unknown property and the three parse errors).
- Codes the small tasks cannot show: `try`, `catch`, `throw` not in the web build (FLETJS002, 424 lines); a module
  that cannot be read (FLET1302, 415); a `.fletx` file that does not declare its component (FLET2010, 256); a
  Future that failed and nobody awaited (FLET2032, 158); an extern declaration that does not match (FLET1856, 90).

What this count is not. A line is not a mistake: the same error is printed at each rebuild, the compiler's own
tests expect errors, and sessions quote errors when discussing them. Many of these sessions build the compiler
itself rather than an application: the count does not separate them. A mistake that compiles leaves no line. The
cost of each error is unknown. Step 0.2 does the real reading.

### 2.3 The tools written in Froglet

- The `frog` command exists in Froglet (`Tools/FrogCliSelfHost`), on branch `work/dec15-integration` on the forge,
  not on main.
- Checked on 2026-12-16 with the binary built from `feat/selfhost-cli` on 15 December: it accepts a program without
  a standard package and refuses `include std.math` (FLETSH04: the standard packages are served by 13 "generated
  module providers", C# code that produces Froglet source). **No program that uses a standard package compiles
  without C# today.** Nothing in this plan reaches a user before that is lifted.
- Another agent compared the two compilers on 81 of the 100 reference programs (its report, not re-run): 77 give
  the same output, the other 4 hit this refusal. `split`, `s[i]`, the field default and the returned lambda fail on
  both, so the surface failures hold for the real language.

### 2.4 Not known

- Whether a shorter text, or a tool that repairs spellings, makes a model deliberate less. S3 depends on it.
- Where agents are lost when they build an application, and what it costs them.
- The size of the work on the standard packages.
- Anything measured on purpose with a model that is not Claude.

## 3. Rules of the plan

- R1. **Froglet stays Froglet.** The author keeps a list of what is never aligned with another language. Until he
  writes it, the default is the strictest one: no step changes what valid Froglet means.
- R2. **A repair never touches valid Froglet, and a compile follows every repair.**
- R3. **One dialect.** `frog check`, `run`, `build` and `test` accept canonical Froglet only, always. Repairing is
  an explicit command, `frog fix`, which rewrites the file and prints what it changed. There is no forgiving mode.
- R4. **Measure before building.** Every step has an output, a result that stops it, and a cost named before.
- R5. **Judges are private and feed nothing.** The exam, the blind suite and the depth tasks feed no rule, no
  example and no text; they are left out of everything published; a fifth of them is replaced each year.
- R6. **A change to the language needs evidence and the author's yes**: seen with two families of models (the logs
  hold two) and in at least ten sessions that build an application, not the compiler.
- R7. **A repair rule has the entry bar of R6, and an exit**: a rule that no stored answer uses in a replay, and
  no session of the last twelve months shows in the logs, is removed.
- R8. **No C#. A run that calls a hosted model needs the author's yes with its size. Nothing is scheduled.**
- R9. **Only verified code is published**: it compiles and gives its stated output on the reference compiler. The
  author approves the list of folders, not each file.
- R10. **The logs are the author's private data.** They are read only on his machines, by scripts and by his own
  agents. Counts and codes may go into the repository; no excerpt of a session does, and nothing from a log is
  published.
- R11. **One reference compiler per comparison.** A before and an after are always graded by the same compiler.
  Today the reference is the C# engine and the language does not change. When track S reaches parity the reference
  becomes the Froglet-written compiler, every stored answer is replayed on it, and those replays are the new
  baselines. Language changes land only after that switch.
- R12. **Runs are pinned.** Each run records the exact model id and the version of the agent tool, and measures
  that tool's fixed share again.

## 4. Sorting a failure

| Kind | What it is | Example | Remedy |
|---|---|---|---|
| A. Spelling | Right idea, another language's name for something Froglet has | `.size`, `Boolean`, `val` | A certain repair in `frog fix` |
| B. Gap | Something every language has and Froglet lacks | `split`, `insert` | Add it |
| C. Trap | Compiles, or fails only when running, and means something else | `0..n`, `substring(a, b)`, `s[i]` | A decision on the language |
| D. Own construct | Froglet writes it its own way | `match`, `record … with`, `init` | Teach: text, example, message |
| E. Unknown feature | The model does not know it exists: it invents or avoids it | `pool`, a store, a plugin | Lookup, scaffold, a message that names it |
| F. Rule misread | The rule of a deep feature is broken | a Future nobody awaits, a permission | The compiler refuses and states the rule |
| G. Project mechanics | Files, modules, manifests, build | a module that cannot be read | Scaffold, `frog doctor`, message with the fix |
| H. Backend gap | Valid Froglet that one backend refuses | `try` in the web build | Close the gap, or refuse it when compiling |
| I. The model's mistake | Wrong logic or design | | Ordinary feedback |

Order of the questions, first yes wins:

1. Valid Froglet that means something else than in the language it comes from? **C.** No tool may touch it.
2. Valid Froglet that one backend refuses? **H.**
3. Refused, and Froglet has the same thing under exactly one other text? **A.** Froglet never gets a second name
   for what it has. A repair that needs a type or a scope lives in the compiler.
4. A name for something Froglet lacks, with one meaning in every major language? **B.**
5. A construct or feature of Froglet's own? **D** if written wrongly, **E** if unknown, **F** if its rule is broken.
6. About files, modules or the build? **G.** Otherwise **I.**

## 5. The work

### Track 0: evidence. No model call. Starts today.

**0.1 Sort the stored answers.** 490 answers are stored outside the exam. A script gives a kind to each failing
one whose first diagnostic decides it; an agent sorts the rest; what stays unclear, 20 cases at most, goes to the
author.
- Output: counts per kind and per form.
- Stops the plan if: more than a fifth of the failures get no kind. Section 4 is then rewritten first.
- Cost: one agent session; the author reads at most 20 cases.

**0.2 Read the logs.** Definitions, from marks that exist in the logs. A *round* is one command of an agent that
compiles or runs Froglet (`frog check`, `run`, `build`, `test`, or a script that calls them) whose result holds an
error line. An *episode* is a run of rounds on the same file, closed by such a command whose result holds no
error line for that file. An episode belongs to an *application* or to *the compiler's own work* by the path of its
file. Only application episodes make the map.
- Output: per area (core, modules, async, interface, native, backends), the episodes, their rounds and their
  codes; the 30 longest application episodes, read by an agent on the author's PC (R10) and sorted with section 4.
- Stops: if fewer than 100 application episodes exist, the logs cannot carry the map and the depth tasks become
  its only source. If fewer than one application episode in ten lasts three rounds or more, depth is not where the
  cost is: 3.5 and 4.3 are dropped and the plan is rewritten around the surface.
- Run again at every checkpoint: this is how the language feeds on real work.
- Cost: two agent sessions.

**0.3 Size the standard packages.** List the 13 providers; print the Froglet source each generates (running the
existing host is not editing it); list the native functions each needs and which the Froglet VM and the C runtime
already have.
- Output: one table and an estimate per package. It feeds decision 1.
- Cost: one agent session.

**0.4 Write the judges.** A blind surface suite of 60 tasks. Twelve depth tasks to start, in the areas 0.2 ranks
first: each is a starting project, a statement and tests; its reference solution passes and a deliberately wrong
one fails. Writers see no rule and no stored answer.
- Stops, per task: a depth task whose reference cannot be made to pass in one session is dropped and reported:
  that area is not usable yet, which is a finding for track 3.
- Cost: two sessions for the surface suite, three for the depth tasks.

**0.5 The depth driver.** A shell script for the agents machine. It copies a task's project to a scratch folder,
runs a tool-using agent there with the statement, runs the task's tests, and records the turns and tokens the
agent reports and the rounds of its transcript. It changes nothing in the C# harness. It is first tried with a
scripted agent that copies the reference solution, so no model is called.
- Stops: if the agent cannot be confined to the scratch folder, no depth trial is run.
- Cost: one agent session.

**Checkpoint 1.** When 0.1 to 0.3 are done, this plan is read again against their results and rewritten. Nothing
below starts before, except the decisions.

### Track S: the standard packages served from Froglet. The critical path.

- S.1 is 0.3. S.2: one package at a time, the most used first, each tested by the usage examples that import it.
- Done when the 100 reference programs and the 402 examples give the same output on the Froglet-written `frog` as
  on the C# engine, at the same commit. Then the reference switches (R11): **checkpoint 2**.
- Stops: the author sets a ceiling after 0.3. If the first two packages cost more than twice their estimate, the
  work stops and the plan is rewritten.

### Track 1: publication

- 1.1 The author decides what is public and where: the book (`Site/`), the usage examples, canonical programs.
- 1.2 Publish what is settled, by one command that rebuilds the public copy from the repository. It leaves out
  every judge (R5), everything unverified (R9), and every example that uses a form of appendix A not yet decided:
  what is published today is what the next models will learn, traps included.
- Why early: models only know what was public before their training ended *(guess: 6 to 18 months of delay)*.
- Stops: nothing is published while decision 2 is open. Cost: one agent session, and the author's reading of the
  list of folders.

### Track 2: trials. Each needs the author's yes.

| Trial | Question | Size, one run | Decides |
|---|---|---|---|
| 2.1 | Does telling the model that `frog fix` repairs spellings lower its output tokens? | 100 calls | Whether S3 is reachable |
| 2.2 | Do examples fetched by keyword raise the first-answer pass rate? | 150 calls | Whether `frog example` is worth building |
| 2.3 | Do the same habits appear with another family? | free from the logs; 100 calls on access the author provides | R6 |
| 2.4 | A tool-using agent on the 12 depth tasks, with nothing added | about 360 calls *(guess: 30 a task)* | The depth baseline and its aim |

One run of 2.1, 2.2 and 2.4 is about 610 calls on the author's subscription. An exploratory trial runs once. A
figure that goes into a public claim needs three runs: about 1,800 calls for all three.

### Track 3: the language. The author's decisions; lands after checkpoint 2.

Order of preference for each trap, so that Froglet stays itself: first move a failure from run time to compile
time, which changes no meaning; then give two names that cannot be confused; only last change what a text means.

- 3.1 The list of R1. 3.2 The traps of appendix A, with their counts from 0.1 and 0.2. 3.3 The gaps of appendix B.
- 3.4 Backend gaps: a table built by tests of what each backend accepts; each gap closed, or refused when
  compiling with the backend named.
- 3.5 Deep rules checked only when running (kind F) become compile-time refusals where possible, the most frequent
  in 0.2 first.
- Every change of existing behaviour ships with a formatter rule that moves existing code with the same meaning,
  and the compiler written in Froglet must compile itself to the same result before and after.
- Stops: a change whose formatter rule cannot move the repository's own Froglet without a failing test is not made.

### Track 4: `frog` for agents, in `Tools/FrogCliSelfHost`. After checkpoint 2, in this order.

- 4.1 **Messages.** They cannot change a program. An unknown member lists the nearest real members with
  signatures, five at most. A foreign construct names Froglet's and shows two lines. A deep rule is stated.
  `--format agent` prints one line per diagnostic. Order: the codes that weigh most in 0.2.
- 4.2 **Lookup.** `frog example <words>` over the verified examples; `frog doc <type or package>`; `frog brief`,
  the short text, generated, each line tied to a verified example so that a change of the language that breaks the
  example breaks the build.
- 4.3 **Scaffolds.** `frog new --template <area>` writes a small canonical project per deep area.
- 4.4 **`frog fix`** (R3): the box ported to Froglet, plus repairs attached to diagnostics with a level. It applies
  the `certain` ones, rewrites the file, compiles, and prints one line per repair. `to check` fixes are only
  printed. `frog check` prints the fix it knows for each error.
- 4.5 Optional: a hook for tools that have them; agent instruction files written on request.
- Judged by a replay of the stored answers, then by the judges. Stops, per item: after its first five codes or
  first two templates, an item that moves neither S1 nor D1 beyond the noise of the judges is not continued.

### Track 5: two experiments

- 5.1 **The local corrector.** A trial with an existing open model, no training, on the blind suite. It continues
  only if it lowers the hosted tokens per solved task by a tenth or more against `frog fix` followed by one round
  of the compiler's messages, within 2 GB of memory and 5 seconds per correction on the author's laptop. Sizes:
  appendix C.
- 5.2 **A loop that generates programs.** One round by hand. It continues only if it gives the author at least
  five proposals he accepts.

## 6. Order

| Phase | What | Ends at |
|---|---|---|
| 1, now | Track 0; decisions 1 to 3 | Checkpoint 1: the plan rewritten from the evidence |
| 2 | Track S; trials 2.1, 2.2, 2.4; publication of what is settled; track 3 decided | Checkpoint 2: parity, reference switched, baselines replayed |
| 3 | Tracks 3 and 4 land, judged on the blind suite and the depth tasks | Checkpoint 3: aims met or not |
| 4, if earned | Track 5 | – |

If S proves too large, the plan still gives the map of failures, the judges, the public corpus and the language
decisions. It gives nothing a user's agent runs.

## 7. Measures

Surface, on the blind suite (60 tasks, three runs: 180 attempts, which tells 95 % from 90 % but not from 93 %).
The exam stays as a second, smaller judge. A first answer is one call to the model.

| | Measure | Today | Aim |
|---|---|---|---|
| S1a | First answer passes as written, Haiku 5.5 | 16 of 30 on the exam; 58 of 120 on wide | reported; expected to move with track 1 only |
| S1b | First answer passes after `frog fix` | 28 of 30 on the exam; 82 of 120 on wide (with the box) | 171 of 180 |
| S2 | S1b for Haiku 4.5 | 108 of 200 (with the box) | 162 of 180 |
| S3 | Tokens per solved task over Python's, with and without the agent tool's fixed share | 2.3 to 4.0; about 3.4 to 6.5 | 1.2; about 1.4. Provisional until trial 2.1 |
| S4 | Programs that compile and give a wrong result | not counted | counted, then near Python's |

Depth, on the depth tasks with the driver of 0.5. Aims are set after trial 2.4.

| | Measure |
|---|---|
| D1 | Rounds of check until the tests pass |
| D2 | Tokens until the tests pass |
| D3 | Lost episodes: three failing rounds in a row on the same code |
| D4 | Lookups made, and the tokens they returned |

Health, at every checkpoint.

| | Measure | Bound |
|---|---|---|
| H1 | Passes turned into fails by a repair, over all stored answers and all valid Froglet in the repository | 0 |
| H2 | Repair rules: how many, and uses of each (R7) | each rule earns its place |
| H3 | Changes of meaning outside the author's decisions (R1) | 0 |
| H4 | Hosted-model calls spent, per step | named before, counted after |
| H5 | Open decisions past the step they block | 0 |

## 8. Decisions for the author

| # | Decision | Blocks | If no answer |
|---|---|---|---|
| 1 | Is serving the standard packages from Froglet part of this plan, and with what ceiling? | Tracks S, 3, 4 | Asked again with 0.3's estimate; until then only track 0 runs |
| 2 | What is public, and where? | Track 1 | Nothing is published |
| 3 | What Froglet never aligns (R1) | Track 3 | No text changes meaning; only compile-time refusals, additions and repairs |
| 4 | Which trials, and when | Track 2 | None runs |
| 5 | The traps of appendix A | 3.2 | Each failure moves to compile time; nothing else changes |
| 6 | Access to another family of models | 2.3 | The logs alone answer it |
| 7 | The machine for open models | Track 5 | Track 5 does not start |
| 8 | When the Froglet-written `frog` replaces the C# one for users | Anything reaching users | At checkpoint 2 |

## 9. Drifts, and what guards against each

| Drift | Guard | Signal |
|---|---|---|
| Froglet becomes Kotlin through small yeses | R1, R6; track 3's order of preference | H3 |
| Two dialects | R3: no forgiving mode; `frog fix` rewrites | a file that `frog check` refuses after `frog fix` |
| The score is optimised, not the use | R5; S1a beside S1b; the depth measures | S1b rises while S1a, D1 and D2 do not |
| Rules pile up and one misfires | R2, R7 | H1 above 0; H2 growing |
| The judges leak into training data | R5: private, left out of publication, a fifth replaced each year | a model that passes a judge and fails its replacement |
| The series breaks silently | R12 | a run without a model id |
| Two compilers drift apart | R11 | a comparison graded by two compilers |
| The map of the logs goes stale | 0.2 run again at each checkpoint | – |
| The tooling becomes the product | S is the critical path; stop rules on tracks 4 and 5 | S not moving while other tracks do |
| Calls multiply | R8, H4 | H4 above what was named |
| Models learn from model-written code | R9 | – |
| The logs leak | R10 | an excerpt in the repository |
| Decisions pile up | Section 8: each has a default | H5 |

## 10. Limits, even if all of it works

- A model cannot know what it has never seen. In depth it must look things up, which costs tokens; the fair
  comparison there is an unfamiliar library in Python, and this plan does not run it.
- No repair guarantees what a program means. Tasks graded by their output cannot see wrong code beyond their tests.
- Only Claude is measured on purpose, unless the author provides other access.
- One person decides and reviews: the plan moves at the speed of his answers.
- Each generation of models brings other habits; an aim tied to one model ages with it.
- Nothing here measures adoption.

## 11. Not verified

- The comparison of the two compilers: another agent's report, on 81 programs.
- Whether the language can add a method to an existing type from source (none found in this branch's `.flet`
  files, one search).
- Every figure of appendix C, and the licences of the candidate models.
- Section 2.2 beyond its counts; in particular the share of application work in the logs.
- That an agent can be confined to a folder on the agents machine (0.5).
- What MoonBit measures on its side.

## 12. Left to the builder

The format of a repair and of an alias annotation; how `frog` talks to a local model; the fence around
model-written Froglet when the Froglet-written compiler grades; the exact output of the lookup commands; the
scripts of 0.1, 0.2 and 0.5.

## 13. What can start tomorrow

0.1 and 0.3, as written. 0.2, its script first. 0.5. The surface half of 0.4. The depth half of 0.4 waits for
0.2's ranking of areas.

## 14. History

- **Version 1** (18adf25d): five kinds of failure, one layer each, a local corrector, a loop. A builder's reading
  found nine open questions, seven wrong figures and four contradictions.
- **The author's objections**: no translation from Kotlin; Froglet has its own rules and changes; version 1 only
  treats the surface.
- **Self-review** (336be2bf): ten weak points, among them a token ratio flattered by a fixed share, an aim resting
  on a guess, small samples, the standard packages blocking everything, a corrector that may not pay.
- **Version 2** (f9b45819): two regimes; a first count of the agents' logs; nine kinds of failure; rules against
  the drifts; tracks with stop rules; publication first; the corrector and the loop demoted to experiments.
- **Review 1, by an independent reader**: would not start it as written. Kept from it: depth had no grader (now
  0.5); reading the logs contradicted the privacy rule (R10 rewritten, episodes and rounds defined, application
  work separated from compiler work); publishing first would teach the next models today's traps (1.2 filters
  them); the surface aim sat inside the noise of 15 tasks and counted a mode users had to ask for (S1a and S1b,
  180 attempts, `frog fix` as an explicit command instead of a mode); before and after were graded by two
  compilers (R11); several steps had no stop rule or cost (added); the entry and exit bars of rules were loose (R6,
  R7); the trap table leaned towards Kotlin (order of preference in track 3, defaults in section 8); three aims of
  section 1 had been dropped without saying (now said in section 1); the calls were never totalled (track 2);
  judges could leak (R5); runs were not pinned (R12); decisions had no default (section 8); eight figures corrected.
  Not kept: retiring the exam (it stays as a second judge, named as such); a script-only reading of the logs (the
  author approved their use on 2026-12-16; R10 bounds it and he can narrow it).
- **Version 3**: this one.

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

Measured on the C# engine, to be measured again on the reference compiler. String: `split`, `lastIndexOf`,
`trimStart`, `padStart`, `repeat`, `compareTo`, parsing a number, a loop over characters. List: `insert`,
`remove(value)`, `sorted`, `reversed`, `first`, `sortBy`, `addAll`, `+`, `removeLast`. Map: `keys`, `values`,
`getOrDefault`. Set: `union`, building from a list. Reported as missing features, each to be checked: generic
classes, methods in enums and records, match guards, tuples, varargs, default methods in interfaces.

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
```

The first file gives the lines, the codes, the families and, after `sort -u`, the different errors. The second
gives, per session, how many times each code appears, and the split between Codex and Claude Code by its path.
