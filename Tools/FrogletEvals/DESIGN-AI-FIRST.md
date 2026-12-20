# Plan: Froglet that an AI writes well, on the surface and in depth

Measured on 2026-12-16, revised on 2026-12-17. Version 6 (section 13 gives the history). Status: draft for the
author. Nothing in it is built.

Figures come from `HANDOVER-froglet-evals.md` and `Tools/FrogletEvals/README.md` on this branch, or from the
commands of appendix D. A sentence marked *(guess)* or *(not measured)* is to be replaced by a measure. Aims and
costs are this plan's proposals. Steps are named P1.1…, trials Q1…, judge runs J1…, so that "section 2.1" always
means a section of this document.

## 1. Aim

Froglet is finished when people adopt it because their AI writes it correctly and cheaply. The author's words
(2026-12-16, translated): the language should feed itself; a model should write it in one shot nearly everywhere,
with almost no re-reading cost and no more tokens than for Python; it should not take a very strong model; the last
layer of help would be a small local model that corrects code, on a laptop with 16 GB of RAM and no graphics card.

He also said: Froglet is not Kotlin with other names, it has its own rules and it changes; and repairing spellings
only treats the surface of the language: on everything else a model will be lost.

On 2026-12-17 he added: the language, most libraries and LilyFrame, with MOSS and `.fletx`, will be public;
the interfaces an AI writes for him in `.fletx` come out too basic, well below what the same AI writes in HTML
and CSS, although the markup is HTML tags in the end; and the plan should break the limits it lists, not only
list them. Section 9 answers that.

Two regimes, two aims:

- **Surface**: one file, the core of the language. Aim: right at the first answer.
- **Depth**: a real project: several files, packages, async, `pool`, actors, stores, plugins, the interface,
  native builds, permissions. No model knows these in advance. Aim: it finds out quickly and is never lost.

Where this plan stands against his words:

- **"No more tokens than Python."** Today one attempt in Froglet costs 2.6 to 4.4 times one in Python. Two causes
  (section 2.1): what the Froglet prompt carries and Python's does not, mostly the text that teaches the language
  (about 400 to 1,500 tokens), and a longer answer (about 230 to 930 tokens more). Strict parity is impossible
  while a text is given. The aim is 1.3: a text of 150 tokens and an answer as short as Python's would give that
  (a calculation). Trial Q1 says whether the answer can shrink.
- **Where Froglet can do better than Python.** Python is cheap on what every model has memorised. On code no
  model has seen, a private library or a new package, Python has what the library's author wrote down, type
  hints when there are some, and otherwise fails when it runs; Froglet has types everywhere, an interface file a
  model can read in one go and a compiler that answers. The second aim is therefore that not
  knowing a library costs less in Froglet than in Python (Q6). It is a hypothesis until measured.
- **"One shot nearly everywhere"** has an aim on the surface only. In depth the aim is set after a first baseline.
- **"Not a very strong model"**: measured with Claude's small models, and with an open model run at home if he
  allows it (Q5).
- **The local corrector** is an experiment that must earn its place (appendix C), not a promised layer.
- **"Feeds itself"**: the errors his agents hit most at work become verified examples by themselves; a change
  to the language is proposed to him and waits for his yes (P1.5).

## 2. What is known

### 2.1 Surface: 100 single-file tasks

One run per figure, graded by the C# engine in its sandbox. "Box": 12 repair rules applied with no model call.

| | First answer passes | After the box | Python twin |
|---|---|---|---|
| Core, 25 tasks, one-line prompt only | Sonnet 4 %, Haiku 5.5 0 % | the same | 100 % (20 tasks) |
| Core, with a text (`kotlin-diff` / `skill`) | Sonnet 76 / 64 %; Haiku 5.5 68 / 72 % | 100 / 100 %; 92 / 92 %, but the rules were written from these very answers | – |
| Exam, 15 tasks no rule was written from, both texts | Sonnet 22 of 30; Haiku 5.5 16 of 30 | 29 of 30; 28 of 30 | – |
| Wide, 60 tasks, Haiku 5.5, both texts | 58 of 120 (56 in the stored run, before one task's checks were corrected) | 82 of 120 (80) | – |
| All 100 tasks, Haiku 4.5, both texts | 82 of 200 | 108 of 200 | 20 of 20 |

- **Three of the twelve rules act after a run-time error** (`s[i]` on a String, a missing map key, an untyped
  lambda). A tool that repairs without running the program cannot do that. The "after the box" column is
  therefore above what `frog fix` will reach until those failures are refused when compiling (P3.1). Step P1.1
  gives the figure with compile-time rules only.
- When the compiler's messages go back to the model for up to three rounds, both models solve 88 % of the core
  tasks, at 4,535 (Sonnet) and 5,338 (Haiku 5.5) tokens per solved task.
- Tokens per solved task with one answer: Sonnet 2,554 and 4,345, Haiku 5.5 3,650 and 4,353; Python 1,094 and
  1,144: 2.3 to 4.0 times Python.
- **Where the cost is** (a calculation from those figures). Multiplying by the pass rate gives the tokens of one
  attempt, passed or not: 1,941 to 3,134 against 1,094 to 1,144. About 560 to 570 tokens of every call are Claude
  Code's own; without them an attempt costs 1,381 to 2,574 against 534 to 584: 2.6 to 4.4 times Python. The
  failures add the rest (3.4 to 6.5 in all).
- **What the excess is made of.** Output per attempt: Sonnet 323 to 359 tokens against 94 in Python; Haiku 5.5 611
  to 1,053 on the core suite and 1,362 to 1,619 on the wide one, against 123; Haiku 4.5 4,939 and 7,360 on the
  wide suite against 629. For Sonnet the longer answer is about 250 of the 850 to 1,700 extra tokens: most of the
  excess is on the input side, the text given and whatever else the Froglet prompt carries. For Haiku 5.5 the
  longer answer is between a quarter and seven tenths of it. Nothing here separates a passing attempt from a failing one, nor
  the text from the rest of the input: P1.1 does.
- The failures are few in kind: of the 40 attempts still failing after the box in the stored wide run, 29 are one
  of 11 habits, 2 are missing functions, 4 are inconsistencies of the language, 3 are the model's own mistakes and
  2 come from a defective task.

### 2.2 Depth: a first count in the logs of the author's agents

His coding agents have written real Froglet for months. Their session logs are on his PC: 1,128 files, 10.6 GB
(105 from Codex, 1,023 from Claude Code). Counted with the commands of appendix D, which take out only the lines
that match `error FLET…: `:

- About 280 sessions contain a compiler error line (278 by one pattern, 280 by the other); 21,642 lines; 336
  different codes; 20 codes make 71 % of the lines.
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

### 2.3 The tools written in Froglet, and the examples

- The `frog` command exists in Froglet (`Tools/FrogCliSelfHost`), on branch `work/dec15-integration` on the forge
  (f9ba1c96 on 2026-12-17), not on main.
- Checked on 2026-12-16 with the binary built from `feat/selfhost-cli` on 15 December: it accepts a program without
  a standard package and refuses `include std.math` (FLETSH04: the standard packages are served by 13 "generated
  module providers", C# code that produces Froglet source). **No program that uses a standard package compiles
  without C# today.** No change to the compiler or to `frog` reaches a user before that is lifted.
- Another agent compared the two compilers on 81 of the 100 reference programs (its report, not re-run): 77 give
  the same output, the other 4 hit this refusal. `split`, `s[i]`, the field default and the returned lambda fail on
  both.
- The usage examples (402, verified) cover the core and part of the depth: 15 on async and `pool`, 10 on actors,
  11 on `std.parallel`, 3 on stores, 4 on modules. They hold no plugin, no interface file, no file, JSON or network
  access and no project of several files: the sandbox that verifies them refuses those. **Nothing serves these
  examples to an agent today.**

- An MCP server exists (`Tools/FrogletMcp`, in C#) with eight tools: check, hover, definition, references,
  explain, fix, test, verify a snippet. None finds an example or lists a type's members by name. Whether the
  author's agents use it is not known. `Bundled/std.core/interfaces/std.fleti` holds the standard library's
  interface in 703 lines.
- **Interfaces.** A `.fletx` file is a Froglet file in which an expression may be markup, with HTML tags. It
  refuses the `style` and `script` elements (FLET1912) and fragments (FLET1910); `style={…}` takes a map, not
  CSS text, and its names are not checked. Styles live in files beside the page: plain `.css`, linked as it
  is, or `.moss`. Typed MOSS, LilyFrame's style language, is not CSS: a style is a named value with variants,
  with no selectors and no cascade. The repository holds 386 `.fletx` files, 358 of them pages of the
  documentation site and 28 others, some of them small examples, and 17 `.moss` files. `frog check` does not
  take a `.fletx` file: its errors come only from a build. No command shows a screen as an image. The plan
  for this layer is `DESIGN-INTERFACES.md`, beside this file.

### 2.4 Not known

- Whether another text makes the answer shorter (Q1). The token aim depends on it.
- Where a newcomer's agent is lost in a project, and what it costs.
- Why the interfaces an AI writes in `.fletx` come out basic. Four guesses: its habits are refused (a `style`
  element, CSS text in `style=`), so the page ends up with no styles; typed MOSS is a language it has never
  seen; it cannot see what it made; it has no rich screen to imitate. The logs support the first two (46
  error lines refuse a `style` element; 248 refuse the standard CSS name of a property MOSS spells its own
  way; 101 fail to include a style file at all), and measure none: a poor screen leaves no error.
- The size of the work on the standard packages.
- Anything measured on purpose with a model that is not Claude.

## 3. Rules of the plan

| | Rule | Guards against | Signal |
|---|---|---|---|
| R1 | **Froglet stays Froglet.** The author keeps a list of what is never aligned with another language; until it is written, no step changes what valid Froglet means. Any change to the language or its library, an addition included, needs evidence and his yes, unless decision 9 lets it through. A new feature no log can ask for (P3.8, P3.9) needs his yes alone. Evidence: ten sessions in the logs, two of them from the smaller family of models, or five stored first answers from two models. A new name follows Froglet's naming, not another language's | Froglet becoming another language through small yeses, in meaning or in vocabulary | H3 |
| R2 | **One dialect, safe repairs.** `run`, `build` and `test` accept canonical Froglet only, always, and never write a file. `frog check` first applies the certain repairs of `frog fix` to the project's own files and prints each change (file, line, rule, before and after), then checks what is left; `frog check --no-fix` or `fix { auto = off }` in `project.pad` turns that off *(the author's ruling, 2026-12-18; until then `check` only reported)*. A repair acts only on text the compiler refuses, never on a program that compiles; a certain repair is one whose rule says so, the others are printed and not applied; a repair that adds an error is undone; categories turned off in `project.pad` are left alone; a form the project denies with `syntax.deny` is rewritten to the form it allows; a file that needs more than a few repairs is refused as not being Froglet. A rule that nothing uses for twelve months, among answers and sessions that did not serve to write it, is removed | Two dialects; rules that pile up; repairs replacing knowledge; a repair the model does not see | H1, H2, S1c |
| R3 | **Measure before building; the plan is not the product.** Every step has an output, a result that stops it and a cost named before; at twice its cost it stops and reports. After this version the plan changes only when a stop rule fires or the author decides; a checkpoint amends it by a page at most and hands him something he can use | Building on guesses; the plan rewritten instead of the work done | H5 |
| R4 | **Judges are private and feed nothing.** They feed no rule, no example and no text. They are kept outside `suites/`, outside what the lookup pack indexes and outside what is published. Final judges are used at checkpoints only; decisions inside a phase use the development judges. A fifth of the final judges is replaced each year | The score optimised instead of the use; judges leaking into training data | The pack builder fails if it meets a judge; a decision inside a phase that cites a final judge |
| R5 | **No C#. A run that calls a model through the harness or the driver needs the author's yes with its size. Nothing is scheduled** | A frozen compiler edited; calls multiplying | H4 |
| R6 | **Only verified code is published or served**: it compiles and gives its stated output on the reference compiler, and is verified again when the reference changes. The author's own programs come first; machine-written examples are marked as such | Models learning from wrong or machine-styled code | A published file without its verification |
| R7 | **The logs are the author's private data.** They are read on his machines, by scripts. Episodes are read by an agent of the same family that wrote them, so their content goes only to a provider that already has it. Counts and codes may go into the repository; no excerpt does, and nothing from a log is published | A leak | An excerpt in the repository |
| R8 | **One reference compiler per comparison, and pinned runs.** A before and an after are graded by the same compiler. Today the reference is the C# engine and the language does not change. When the library is served from Froglet (P2.1) the reference becomes the Froglet-written compiler: stored answers are replayed on it, agent trials are run again, and those are the new baselines. Each run's script records the exact model id and the agent tool's version beside its report | Two compilers drifting apart; a series that breaks silently | A comparison graded by two compilers; a run without a model id |

Three drifts have no rule, only a guard: the author's agents taken for users (the depth driver runs in an empty
setting, and no aim is justified by the logs alone); the tooling becoming the product (phase 1 ships something
first; every item of phase 3 has a stop rule); decisions piling up (each has a default, section 8).

## 4. Sorting a failure

| Kind | What it is | Example | Remedy |
|---|---|---|---|
| A. Spelling | The compiler refuses it; Froglet has the same thing under one other text | `.size`, `Boolean`, `val` | A certain repair in `frog fix` |
| B. Gap | Something every language has and Froglet lacks | `split`, `insert` | Add it, under R1 |
| C. Trap | It compiles, runs, and means something else than the writer meant | `0..n`, `substring(a, b)`, `"$x"` | The author's ruling; no tool may touch it |
| D. Own construct | Froglet writes it its own way | `match`, `record … with`, `init` | Teach: text, example, message |
| E. Unknown feature | The model does not know it exists: it invents a name or avoids the feature | `pool`, a store, a plugin | Lookup, starting project, a hint that names it |
| F. Late failure | It compiles, then fails when running | `s[i]` on a String, an untyped lambda, a Future nobody awaits, a permission | The compiler refuses it and states the rule, when the refusal is right for every program that reaches it; otherwise it is a change for the author (decision 9) |
| G. Project mechanics | Files, modules, manifests, build | a module that cannot be read | Starting project, message with the fix |
| H. Backend gap | Valid Froglet that one backend refuses | `try` in the web build | Close the gap, or refuse it when compiling |
| I. The model's mistake | A wrong result with none of the forms above | | Ordinary feedback |

Order of the questions, first yes wins:

1. It compiles and runs, and another language reads the same text differently? **C.**
2. It compiles and fails when running, on every backend? **F.** On one backend only? **H.**
3. Refused, and Froglet has the same thing under exactly one other text? **A.** Froglet never gets a second name
   for what it has. A repair that needs a type or a scope lives in the compiler.
4. A name for something Froglet lacks, with one meaning in every major language? **B.**
5. A construct or feature of Froglet's own? **D** if written wrongly, **E** if unknown.
6. About files, modules or the build? **G.**
7. A wrong result with none of the above in the text? **I.** Anything else is **unsorted**, and counted as such.

Kind E leaves no error when the model avoids the feature. It is seen only by checking whether a solution used the
feature its task called for (measure D5).

## 5. The work

Costs are in agent sessions *(guesses)*, on the author's subscription like all his agents' work; R3's rule of
twice applies. No step of phase 1 calls a model through the harness or the driver.

### Phase 0: the paperwork. The author's decision 0.

`SPEC.md` still says that all compiler work is in C#, and `TASK.md` on this branch only allows shipping the
harness. Under `CONVENTIONS.md` no step below may start as things are. Needed: a dated line in `SPEC.md` (the C#
compiler is frozen; the Froglet-written compiler becomes the reference when the library is served from Froglet;
measuring scripts may be shell scripts, tools that ship are written in Froglet), and a `TASK.md` per phase that
lists its files and says whether its steps may run side by side: today's says one task at a time. Cost: ten minutes of his, one session of an agent.

### Phase 1: evidence, and something his agents can use

**P1.1 Sort the stored answers.** 490 answers are stored outside the exam, in `~/evals-out` on the agents machine.
The 50 given with no text are written in another language and are left out: 440. A script gives a kind to each
failing one whose first diagnostic decides it; an agent sorts the rest; what stays unclear, 20 cases at most, goes
to the author.
- Output: counts per kind and per form; the share only a repair can remove and the share the language or the
  teaching must remove; the split of an attempt's tokens between the text, the rest of the input and the answer,
  for passing and failing attempts apart; the "after the box" figures replayed with compile-time rules only
  (`repair --rules`, no model call). These set the aim of S1a and correct "today" for S1b.
- Stops the plan if more than a fifth of the failures are unsorted: section 4 is rewritten first.
- Cost: 2 sessions.

**P1.2 Size the standard packages**, on `work/dec15-integration`. First find an existing way to print what each of
the 13 providers generates (a command, a test, a debug flag). If there is none without writing C#, read the
providers' sources instead: reading is not editing.
- Output: per package, the Froglet it generates, the native functions it needs, which of them the Froglet VM and
  the C runtime already have, and an estimate. It feeds decision 1 and P1.4.
- Stops: after 3 sessions without a table it reports what it has, and decision 1 is taken without an estimate.
- Cost: 3 sessions.

**P1.3 A Froglet-first text.** Today's short text opens with "Froglet reads like Kotlin. Only the differences".
The new one presents Froglet's own constructs and rules first and names no other language. For interfaces it teaches typed MOSS as recipes, as `DESIGN-INTERFACES.md` says (U1.1). Two forms: as rules,
and as examples to copy. Each line is tied to a verified example, so a change of the language that breaks the
example breaks the text's build.
- Judged by Q1. Stops: if neither form does as well as today's text, today's stays and the reason is written.
- If Q1 does not run: the new text goes to his own agents unjudged, and the harness keeps today's.
- Cost: 2 sessions.

**P1.4 The lookup pack.** Files an agent searches with the tools it already has: the 402 examples indexed by
keyword and by error code; one page per type and per standard package with its real members and signatures; the
book's chapter for each deep area; a dozen lines for a project's instruction file that say where the pack is.
The same lines say how to reach the MCP server that exists: its hover and definition tools already tell whether
a member exists.
First find the existing source of a type's real members (`frog api`, `.fleti` files, the language server, the
sources P1.2 prints). Pages are generated, never written by hand: what cannot be generated is left out and
reported.
- Judged by Q2 on the surface and Q4 in depth. Stops: if it moves neither, it is not grown; the examples stay.
- Cost: 3 sessions.

**Checkpoint 1a**, after about 14 sessions (P1.9 and the audit of P1.10 run with these). The author holds: the table of failures and
the true split of the cost; the size of the library work; a text and a pack that his own agents can use the same
day; a way for an agent to see the screen it wrote.

**P1.5 Harvest the logs.** A script, run again by the author's command at each checkpoint.
- A *round* is one command of an agent that compiles, runs or tests Froglet and whose result holds an error line.
  An *episode* is a run of rounds in one session on the same project folder, or on the same file when the command
  names one. It is *closed* by such a command with no error line, and *unclosed* if the session ends first: an
  unclosed episode is counted as abandoned. A session is *application work* or *compiler work* by its working folder
  and its commands.
- Output 1, the map: per area, the episodes of application work, their rounds, their codes, the unclosed ones,
  the throwaway files written to probe the language, and whether the pack's files were opened.
- Output 2, the queue: the 20 heaviest groups of errors that are new since the last harvest (same code, same shape
  of message) and seen in three sessions or more. For each, an agent writes a small example that shows the Froglet
  way, or takes the nearest real member from the pack, and the compiler verifies it. **A verified example enters
  the pack at once**, marked machine-written, and is listed for the author afterwards: it changes nothing in the
  language. Whatever would change the language, a repair rule or a message of the compiler is a line he accepts
  or refuses (R1), unless decision 9 says he is told afterwards; an accepted line gets its example too. This is how Froglet feeds on real work: knowledge by
  itself, the language by his yes.
- The 30 longest and the 30 unclosed episodes of application work are read by an agent (R7) and sorted with
  section 4.
- Stops: if fewer than 100 episodes of application work exist, the logs cannot carry the map and the depth tasks
  do it alone. If at the next harvest no session opened the examples the queue added, the queue stops adding.
- Cost: 6 sessions the first time, 1 per harvest.

**P1.6 The depth driver.** It fixes what a depth task is: a starting project, a statement, tests, a reference
solution, a wrong one, and the feature a good solution uses. A shell script for the agents machine copies the
project to a scratch folder, runs a tool-using agent there in an empty setting, with no notes of the author's,
runs the tests, and records the tokens the agent reports and the rounds of its transcript. It is a measuring
script, changes nothing in the C# harness, and is first tried with a scripted agent that copies the reference.
- Stops: if a real agent cannot be confined to the scratch folder (seen in Q4's first two tasks), no depth trial
  is run.
- Cost: 2 sessions.

**P1.7 The judges.** Written by fresh agents whose brief holds no rule and who read no stored answer; kept as R4
says.
- Surface, final: a blind suite of 120 tasks, 20 of them with a Python twin. Development: the exam, and replays.
  Tasks are written as families with parameters, so that a run can draw fresh instances: a leaked instance is
  then worth nothing, and the sample is not bounded by what was written. One script runs the judges on a model
  named on its command line and lists the habits it shows; it is run again for each new model, with the
  author's yes for its calls.
- Depth, development: 12 tasks, one per area: several files; a package; an async pipeline; `pool`; actors; a store
  with a plugin; a `.fletx` screen; an extern function; a permission; file and JSON access; the web backend; a
  module that exports to another. Twelve final tasks are written before checkpoint 3 by other writers.
- An area whose reference cannot be made to pass in two sessions is not dropped in silence: it lowers D1 and
  becomes the first item of phase 3 for that area.
- Cost: 5 sessions for the surface suite, 12 for the depth tasks.

**P1.8 Deep examples that are also starting projects.** For what the usage examples cannot cover (plugins, the
interface, files, JSON and network, several files, native code): small runnable projects cut from the
repository's own working programs, verified with the reference `frog` outside the sandbox on the agents machine.
Three per area. An agent starts by copying one: no change to `frog` is needed.
- Stops: an area with no working program to cut from is reported, not invented.
- Cost: 6 sessions.

**P1.9 Interfaces.** Their plan is `DESIGN-INTERFACES.md`. Two of its steps belong to checkpoint 1a and cost
little:
- the text for interfaces: where styles go, each habit of a model with the form to write, and the traps that
  give no error;
- a script that builds a screen for the web and captures it with the headless browser already on the agents
  machine, so that an agent sees what it made. First check that the `frog` of that machine was built with
  MOSS: `LILYFRAME_ROOT` is not set there today, and an include of a `.moss` file then fails (FLET1280).
- Beside them, when he says yes, that plan's probe U0 on his PC (half a session, counted apart): what the native
  host draws of a plain sheet and of MOSS. P1.9 does not wait for it.
- Judged by Q7, which comes at checkpoint 1b and decides what of that plan follows. Stop: R3's rule on cost.
  Cost: 3 sessions (U1.1 one, counted here and not in P1.3; U1.2 two); the rest of that plan has its own costs.

**P1.10 The first-use path.** The author's requirement of 2026-12-17: a person who has just installed Froglet on
a machine that holds nothing else has a fluid first use, coherent and automatic.
- First an audit, on a clean account of the agents machine: install with the installer as a user would, create
  a project, build it, run it, style it, and start an agent in it. Every manual step, environment variable,
  missing file and silent failure is listed with its cause, in the order a newcomer meets them. The path is a
  script, run again after each fix.
- Then each line is closed in that order, without C#: what the installer ships (MOSS, the text, the pack, the
  examples), what a new project holds (the lines of an agent's instruction file, the entry of the MCP server),
  and what a message says when something is missing. A line that cannot be closed without the frozen C# is
  reported with the step of this plan that closes it.
- Judged by F1. Stop: R3's rule on cost. Cost: 1 session for the audit; the rest is sized by its list.

**Checkpoint 1b.** The author holds: the map of his agents' real work and a first queue; the judges; the deep
examples; and, if he allowed the trials, the baselines.

### Trials and judge runs. Each needs the author's yes. Haiku 5.5 at low effort unless said: the weak model is the target.

| | Question | Size, one run | Decides |
|---|---|---|---|
| Q1 | Three texts on the 100 stored tasks: today's, Froglet-first as rules, Froglet-first as examples. Pass rate, input and output tokens of each | 300 calls | The default text; whether the answer can shrink (S3) |
| Q2 | Examples from the pack, fetched by keyword and added to the prompt | 150 calls | Whether lookup helps on the surface |
| Q3 | For the five heaviest codes: the model's next answer after today's message and after the new one | about 100 calls | Whether a message is worth building (P3.4) |
| Q4 | A tool-using agent on the depth tasks, without and with the pack. Two tasks first, to measure what a task costs; the other 22 runs are asked with that figure | 2 tasks, then 22 runs | The depth baseline and its aims; the worth of the pack |
| Q5 | At checkpoint 1b, with J1: an open model run at home writes the blind suite | no subscription; his machine | What "not a very strong model" means outside Claude |
| Q6 | Unseen code, asked once Q4 has measured what a run costs. One description gives the same small library in Python and in Froglet, with the same names and the same documentation, written by an agent that never sees the tasks; Python gets type hints and a type checker. Six tasks, each run in both languages with a library the model knows (in Python a real, widely used one; in Froglet a port of it with the same names and the same documentation) and with the invented one: what is compared is how much not knowing the library adds in each language | 24 runs; three times for a claim | Whether "not knowing a library costs less in Froglet" can be said (D6) |
| Q7 | Interfaces (`DESIGN-INTERFACES.md`). Six screens described in words and kept as judges; the same model writes each in HTML and CSS, in `.fletx` as things are, in `.fletx` with plain CSS, and in `.fletx` with typed MOSS, with the same help and the same number of builds; then the same session is asked for three changes. All built for the web, put through the same scripted actions and captured in the same browser. Scored against a list of the elements and states each screen must have, then compared side by side by the author and by a second judge, neither knowing which is which. Later, once more on the rewritten MOSS | 24 runs, then 6 | Where the gap comes from, whether typed MOSS lowers what a model produces, and how each way holds when changes are asked for (D7) |
| J1 | At checkpoint 1b: the blind suite and its twins | 140 calls | The surface baseline |
| J2 | At checkpoint 2: stored answers replayed on the new reference; Q4 again | no call; Q4's measured size | The baselines of R8 |
| J3 | At checkpoint 3: the blind suite, its twins and the 12 final depth tasks | 140 calls and 12 runs | Whether the aims are met |

Q1, Q2, Q3, J1 and J3 are about 830 calls. Q4, Q6 and Q7 are 78 agent runs; J2 runs Q4's 24 again and J3 adds
12. The cost of an agent run is not known and is measured before it is asked. Writing Q6's library and tasks and
Q7's six descriptions costs about 4 sessions more. An exploratory trial runs once; a figure that goes into a public claim needs three runs: for J3 that is
280 calls and 24 depth runs more, for Q6 48 runs more.

### Phase 2: the library served from Froglet, and publication

**P2.1 The standard packages, one at a time**, the most used first, each tested by the usage examples that import
it. The critical path of everything in the compiler.
- Done when the 100 reference programs and the 402 examples give the same output on the Froglet-written `frog` as
  on the C# engine, at the same commit. Then the reference switches (R8): **checkpoint 2**, with run J2 and the
  published examples verified again.
- Stops: the author sets a ceiling after P1.2. If the first two packages cost more than twice their estimate, the
  work stops; phase 1 and the publication stand without it.

**P2.2 Publication.** It waits only for decision 2, so it may come before P2.1; decision 5 says which examples
it may hold. One command rebuilds the
public copy from the repository. It leaves out every judge (R4), everything unverified (R6), and every example
that uses a form of appendix A the author has not ruled "keep": what is published is what the next models will
learn *(guess: 6 to 18 months later)*.
- After publication a script reads what can be counted without asking anyone: downloads from the registry, and
  public projects that hold Froglet files.
- Stops: nothing is published while decision 2 is open. Cost: 2 sessions.
- 2026-12-19: the copy command exists, `Tools/PublicCopy/public-copy.sh` (`HANDOVER-public-copy.md`): it rebuilds the
  copy in a local folder from the rulings in `Tools/PublicCopy/rulings.txt`; publishing still waits for decision 2.

### Phase 3: the language and `frog`, after checkpoint 2

In the Froglet-written compiler and `Tools/FrogCliSelfHost`, in this order. A new diagnostic code is registered
where that compiler keeps its codes; if a convention still asks for a C# file, the step stops and asks.

- P3.1 **Late failures refused when compiling** (kind F), the most frequent first: `s[i]` on a String, an untyped
  lambda, a String joined to a `var`. Only refusals that are right for every program that reaches them (decision
  9). A Future nobody awaits fails only when the Future fails: refusing it stops programs that run, and waits
  for his yes.
- P3.2 **The traps and gaps the author ruled on** (decisions 3 and 5, R1). For a trap, in order of preference:
  two names that cannot be confused, then a change of meaning. Every change of existing behaviour ships with a
  formatter rule that moves existing code with the same meaning, and the compiler must compile itself to the same
  result before and after.
- P3.3 **Backend gaps**: a table built by tests of what each backend accepts; each gap closed, or refused when
  compiling with the backend named.
- P3.4 **Messages**: an unknown member lists the nearest real members with signatures, five at most; a foreign
  construct names Froglet's and shows two lines; a deep rule is stated; `--format agent` prints one line per
  diagnostic. Order: the codes that weigh most in the harvest. Judged by Q3, then D2 and D4.
- P3.5 **Hints for unknown features** (kind E): a lint recognises the hand-written equivalent of a deep feature
  and names the feature. Judged by D5.
- P3.6 **`frog fix`** (R2): the box's compile-time rules ported to Froglet, plus repairs attached to diagnostics
  with a level. It applies the `certain` ones; `to check` fixes are only printed. `frog check` prints the fix it
  knows for each error.
- P3.7 **Lookup and starting projects as commands**: `frog example`, `frog doc`, `frog brief`,
  `frog new --template`, over the pack and the deep examples.
- P3.8 **Editions and migration.** A project states its edition. A form that changes keeps compiling under its
  edition for a stated time, and a separate command, `frog migrate`, moves the project to the current edition
  with certainty, or refuses; `frog fix` stays as R2 says. One edition is current: the others are a way out,
  not dialects to keep. A model that learned last year's Froglet stays usable, and the language can go on
  changing. It is a new feature: no log can show a need for it, so the author's yes alone decides. *(His yes:
  2026-12-19. The machinery, with no change of the language yet: `DESIGN-EDITIONS.md`, branch `feat/p3-editions`.)*
- P3.9 **Checks beyond tests**, aimed at S4, which no repair can reach: `requires` and `ensures` on functions,
  tests generated from them, and the same program run on two engines and compared. A new feature too: his yes
  alone decides.
- P3.10 **`frog check` takes a `.fletx` file**, and checks the names in `style={…}` and the MOSS properties
  against MOSS's own registry, naming the nearest accepted form. It needs `std.dom` and `std.ui` served from
  Froglet (P2.1) and a way to call the MOSS compiler from the Froglet-written `frog`.
- P3.11 **The harness written again in Froglet**, as the author asked on 2026-12-16, so that a new measure no
  longer needs a script beside a frozen tool.
- Stops, per item: after its first five codes, hints or templates, an item that does not move its own measure on
  the development judges is not continued. A change whose formatter rule cannot move the repository's own Froglet
  without a failing test is not made.

The experiments that use his machine and not his subscription run beside all this: appendix C.

## 6. Order, and what the author holds at each checkpoint

| When | Work | The author then holds |
|---|---|---|
| Phase 0 | Decision 0 | The right to start |
| Checkpoint 1a, about 14 sessions | P1.1 to P1.4, P1.9, the audit of P1.10 | The table of failures and the split of the cost; the size of the library work; a Froglet-first text and a lookup pack his agents can use |
| Checkpoint 1b, about 35 more (31 for P1.5 to P1.8, 4 to write what Q6 and Q7 need) | P1.5 to P1.8; Q1, Q2, Q4, Q5, Q6, Q7, J1 if he says yes | The map of real work and a first queue; the judges; deep examples to copy; what makes interfaces basic; baselines |
| Checkpoint 2 | P2.1; P2.2 as soon as decision 2 allows | Every program compiles without C#; baselines on the reference compiler; a public corpus |
| Checkpoint 3 | Phase 3 | The language changes and `frog` for agents, judged on the final judges |

If P2.1 proves too large, phase 1 and the publication still stand: they need no change to the compiler.

## 7. Measures

Surface. The final judge is the blind suite of 120 tasks. With 120 tasks a pass rate near 90 % is known to about
five points either way, so 95 % cannot be told from 90 % on one count. A before and an after are compared task by
task: a gain is taken as real when at least eight more tasks start passing than stop passing, with two that stop
at most. A first answer is one call to the model. "Today" counts 15 or 60 tasks under two texts; the aims count
120 blind tasks under one text.

| | Measure | Today | Aim |
|---|---|---|---|
| S1a | First answer passes as written, Haiku 5.5 | 16 of 30 on the exam; 58 of 120 on wide | Set at checkpoint 1a from P1.1: everything that is not kind A |
| S1b | First answer passes after compile-time repairs | 28 of 30 and 82 of 120 with the whole box; lower with compile-time rules only (P1.1) | 114 of 120 |
| S1c | S1b minus S1a: what only a repair rescues | 12 of 30; 24 of 120 (whole box) | Must not grow from one checkpoint to the next |
| S2 | S1b for a weaker model: Haiku 4.5, and an open model if Q5 runs | 108 of 200 (whole box) | 108 of 120 |
| S3 | Tokens of one attempt over Python's, without the agent tool's fixed share, input and output apart, on the tasks that have a Python twin | 2.6 to 4.4 | 1.3, provisional until Q1 |
| S4 | First answers that run and give a wrong result | In every run report; not gathered here | Near Python's |

Depth, with the driver and a weak model. Aims are set after Q4.

| | Measure |
|---|---|
| D1 | Areas that have a task whose reference passes, of the twelve |
| D2 | Rounds of check until the tests pass |
| D3 | Tokens until the tests pass |
| D4 | Lost episodes: three failing rounds in a row on the same code, or a task abandoned |
| D5 | Tasks solved with the feature the task called for |
| D6 | What not knowing a library adds, in rounds and tokens, in Froglet and in Python (Q6). Aim: less in Froglet |
| D7 | Interfaces: the share of the required elements and states that are present and work under scripted actions; how often two judges who do not know which is which prefer one way's screen to another's; of three changes asked for afterwards, how many are done without breaking the rest (Q7). Aim: no large gap with HTML and CSS; six screens show nothing finer |

Health, at every checkpoint.

| | Measure | Bound |
|---|---|---|
| H1 | Passes turned into fails by a repair, over the stored answers and, once `frog fix` exists, over all the Froglet of the repository | 0 |
| H2 | Repair rules: how many, and uses of each | Each rule earns its place (R2) |
| H3 | Changes of meaning, and additions to the library, without R1's evidence and the author's yes | 0 |
| H4 | Model calls and tokens spent through the harness and the driver, per step | Named before, counted after |
| H5 | Open decisions past the step they block; sessions spent on this plan | 0; one per checkpoint |
| F1 | First use: on a clean account, from the installer to a styled screen that runs and an agent that finds the text, the pack and the tools: the manual steps, and the failures (P1.10) | 0 of each. Today: not measured |

## 8. Decisions for the author

| # | Decision | Blocks | If no answer |
|---|---|---|---|
| 0 | The dated line in `SPEC.md` and the `TASK.md` of phase 1 | Everything | Nothing starts |
| 1 | Is serving the standard packages from Froglet part of this plan, and with what ceiling? | P2.1, phase 3 | Asked again with P1.2's estimate; phase 1 and the publication go on |
| 2 | What is public? Answered on 2026-12-17: the language, most libraries, LilyFrame with MOSS and `.fletx`. Still open: where, under which licence, and which libraries stay private | P2.2 | Nothing is published until "where" is said |
| 3 | What Froglet never aligns (R1) | P3.2 | No text changes meaning; only compile-time refusals, and additions under R1 |
| 4 | Which trials and judge runs, and when | Q1 to Q7, J1 to J3 | None runs; the text and the pack go to his agents unjudged and their stop rules wait |
| 5 | A ruling on each trap of appendix A: keep, or will change | P2.2 for the examples that use it; P3.2 | Those examples are left out of the publication; nothing changes |
| 6 | The lines of the harvest's queue that touch the language, except what decision 9 lets through | What P1.5 proposes | A line not answered stays a proposal |
| 7 | The machine for open models | Q5, appendix C | Neither starts |
| 8 | When the Froglet-written `frog` replaces the C# one for users | Phase 3 reaching users | At checkpoint 2 |
| 9 | Three classes of change, so that he is not the bottleneck. By itself: a verified example, a page of the pack, a generated task. Told afterwards: a message of the compiler; a repair rule that passes H1; a late failure refused when compiling, when the refusal is right for every program that reaches it and all the Froglet of the repository and of the public corpus still compiles. His yes: whatever changes what a text means, adds a name, adds a feature, or stops code that compiled and ran | The pace of phase 3; the queue of P1.5 | No: the second and third classes wait for his yes, as decision 6 says; the first goes on, as P1.5 says |

Ruling of 2026-12-18, the author: **every shortcut has a method, and every shortcut can be turned off with
`syntax.deny`.** A shortcut is a short form that does what a named method does (`xs[:2]` and `xs.take(2)`, `xs[:]`
and `xs.clone()`); where it is not denied, both forms compile. First case: `"ab" * 3` with `"ab".repeat(3)`, and
`padStart` / `padEnd`. This is R1's yes for a missing method of an existing shortcut, and for a shortcut paired with
an existing method; anything else still needs his yes. Known on that day: `syntax.deny` is enforced by the frozen C#
compiler only, and no shortcut of the core language has a name to deny.

## 9. Limits, and what breaks each

Every cell of the third column is a step, a trial, a measure, a decision or an appendix item of this plan, or its
companion document.

| Limit | What breaks it | In the plan | What stays |
|---|---|---|---|
| A model cannot know what it has never seen, and a text costs tokens | Tools that answer before the model writes (the pack, the MCP server); publication, so that the next models have seen Froglet; for open models, one adjusted on verified Froglet. Counting by session shows the text's real weight, once per session and not once per task: it does not shrink it | P1.4, P2.2, C4, D3 | A hosted model knows Froglet only after it was trained on it; the text is still paid once per session |
| Python is known by heart | Compete where nothing is known by heart: code no model has seen | Q6, D6 | On exercises every model has memorised, Python stays cheaper |
| A weak model is lost in depth | Projects to copy; late failures refused when compiling | P1.8, P3.1 | What a hosted model writes cannot be held to a grammar; C2 and C3 would do it for a model run at home: C2 is in between, C3 is parked |
| Interfaces come out basic | Show the result as a picture; real CSS inside MOSS's typed styles; the traps and silent cases closed; a native host that says what it does not draw | P1.9, Q7, D7, P3.10, `DESIGN-INTERFACES.md` | Taste; natively, what the host has not reached |
| No repair guarantees what a program means | Contracts, tests generated from them, two engines compared | P3.9 | A wrong statement of what was wanted |
| Only Claude is measured; each generation brings other habits | An open model at home; the judges run again on each new model by one script; a translator for a public benchmark, so that anyone runs any model | Q5, C1, P1.7, C7 | Models nobody can run or pay for |
| Judges leak and are few | Families with parameters, drawn fresh at each run | P1.7 | A family can be learned too: a fifth is still replaced each year |
| The language changes, and what models learned goes stale | Editions and a certain migration; a pack generated from the language, and a text whose every line is tied to a verified example | P3.8, P1.3, P1.4 | A change of meaning without a change of text: R1 forbids it |
| One person decides | Three classes of change; a default for every decision | Decision 9 | His yes on meaning, names and features |
| Only his agents feed it; adoption is not measured | Once public, counts that need nobody's leave: downloads, public projects. A report from users' machines is parked (C6) | P2.2 | Until C6 exists, only his own agents feed the queue |
| The measures are those of a frozen harness | Scripts beside it, then the harness written again in Froglet | P3.11 | – |

Worth the most for the least, with no change to the compiler: putting the answer where the agent already looks
(P1.4 and the MCP server), the two cheap steps for interfaces (P1.9), and Q6 once the cost of a run is known.

What this plan cannot deliver, whatever is done: a hosted model that knows Froglet before it was trained on it;
Python made dearer where models know it by heart; a text that costs nothing; the proof that a language is "the
best for AI". It can show that Froglet is better than it was on its own judges, and where it stands beside other
languages on a public benchmark (C7).

## 10. Not verified

- The comparison of the two compilers (another agent's report, on 81 programs); the count of 13 providers beyond
  the compiler's own message; Haiku 4.5's output figures on the core suite (1,963 and 3,831, in the run reports on
  the agents machine).
- That a command exists to print what a provider generates (P1.2) or a type's members (P1.4).
- Section 2.2 beyond its counts; the share of application work in the logs; that the names of the throwaway files
  mean what they seem to.
- That an agent can be confined to a folder on the agents machine (P1.6).
- Every figure of appendix C, and every cost of section 5.

- Why interfaces come out basic (section 2.4's four guesses); that the author's agents use the MCP server; that
  the `frog` of the agents machine can build a `.fletx` page with MOSS.
- The prior work of appendix C was measured on other languages (Java, C#, Rust, TypeScript, Python, C,
  JavaScript), never on Froglet; the usage a language needs before GitHub lists it (hundreds of public projects,
  by copies of its rules).

## 11. Left to the builder

The format of a repair; the format of the hints a library's author may attach to a member so that a message
recognises a foreign name (never a second name); how `frog` talks to a local model; the fence around
model-written Froglet when the Froglet-written compiler grades; the exact pages of the lookup pack; the scripts of
P1.1, P1.5 and P1.6.

## 12. What can start the day decision 0 is taken

P1.1, P1.2, P1.3 and P1.6 need nothing else. P1.4 waits for P1.2 to find where a type's members come from. P1.5:
its script first. P1.7: the surface suite needs nothing else, the depth tasks wait for P1.6. P1.8 needs nothing
else. P1.9 needs nothing else. The audit of P1.10 needs nothing else. Decision 0 (2026-12-17) lets steps whose files do not overlap run side
by side. None of them calls a
model through the harness or the driver; all of them are agent sessions, about 49 for the phase, the paperwork's one session apart.

If only five can be done: P1.1, P1.4 with its lines for the MCP server (started from the `.fleti` files if P1.2
is not done), P1.9, P1.3 and P1.6. Parked until the author asks for them: P3.8, P3.9, the experiments C3, C6
and C8, and the final depth tasks of P1.7.

## 13. History

- **Version 1** (18adf25d): five kinds of failure, one layer each, a local corrector, a loop. A builder's reading
  found nine open questions, seven wrong figures and four contradictions.
- **The author's objections**: no translation from Kotlin; Froglet has its own rules and changes; version 1 only
  treats the surface.
- **Self-review** (336be2bf): ten weak points, among them a token ratio flattered by a fixed share, small
  samples, the standard packages blocking everything, a corrector that may not pay.
- **Version 2** (f9b45819): two regimes; a first count of the agents' logs; nine kinds of failure; rules against
  the drifts; stop rules; the corrector and the loop demoted to experiments.
- **Review 1** would not start it as written. Kept: a driver for depth; the privacy rule made consistent; traps
  kept out of what is published; `frog fix` as a command instead of a mode; one reference compiler per comparison;
  stop rules, costs and defaults everywhere; eight figures corrected. Not kept: retiring the exam; a script-only
  reading of the logs. **Version 3** (aeb95271).
- **Review 2**, a pre-mortem by a language designer: the author would wait months for anything usable; depth would
  stay unmeasured; episodes an agent gave up were not counted; several stop rules could never fire; an avoided
  feature leaves no error; "feeds itself" was only said; additions could drift the vocabulary; the short text
  frames Froglet as a delta of Kotlin. Kept: all of these. Not kept: dropping `frog fix` as a translation from
  Kotlin (the author asked for the box himself; R2 bounds it). **Version 4** (ed6186c5).
- **Review 3**, by the engineer who would start it, with an audit of 66 figures (58 right). Kept: the token excess
  is mostly the text given, not the model's hesitation, so the aim of 1.3 returns; three rules of the box act
  after a run-time error, which a repair tool cannot do, so "after the box" overstates it (kind F, P1.1's replay);
  no step could start under the present `TASK.md` and `SPEC.md` (phase 0); 120 blind tasks and a task-by-task
  comparison instead of three runs counted as independent; Python twins for S3; the judges kept apart from the
  pack; the queue capped and feeding the pack by itself; starting projects moved to phase 1; an early checkpoint
  after ten sessions; the judge runs sized; an open model run at home; thirteen rules cut to eight, tracks to
  phases, eighteen measures to sixteen; the usage examples do cover async, actors and stores. Not kept: dropping
  the measure for a weaker model, which is what the author asked about.
- **Review 4**, a check that nothing still blocks: fit for approval; ten small corrections made (two counts that
  disagreed, one word used for two things, a trial that used a final judge outside a checkpoint).
- **Version 5** (022f3d80).
- **The author, 2026-12-17**: everything will be public; the interfaces an AI writes in `.fletx` are too basic;
  the plan must break its limits. Added: the aim on unseen code (Q6, D6); the interface step and its twin (P1.9,
  Q7, D7, P3.10); judges as families; editions and checks beyond tests (P3.8, P3.9); three classes of change
  (decision 9); section 9 rewritten as limits and what breaks each; appendix C widened to the experiments that
  run on his machine.
- **Review 5**, of the new part: section 9 credited three steps that did not exist (now P1.7's script, P2.2's
  counts, P3.11); decision 9 contradicted P1.5; an edition's migration broke R2 (now a separate command); Q6 was
  not a fair test (one description for both libraries, type hints for Python, known against unseen); Q7 could be
  gamed (a list of required elements, two judges); the interface diagnosis missed that a `style` element is
  refused; three experiments were research in disguise (parked). All kept.
- **The author, later that day**: a plan of its own for MOSS and `.fletx`, so that they do what CSS does, with
  an analysis of the two languages against what a model already knows: `DESIGN-INTERFACES.md`.
- **Review 6**, of the interface plan, and the author's answer to it: plain CSS first would lose the typed
  variants and break on later changes. That plan now keeps MOSS's typed styles and puts real CSS inside them.
- **Review 7**, a second look at version 6: Q6 could not run, since no Froglet library is known to a model (its
  known arm is now a port of a known library); the experiments were judged on the blind suite against R4; a late
  failure may be refused only when the refusal is right for every program; the counts of sessions left out what
  the trials need written. All kept.
- **Review 8**: fit for approval. Four leftovers corrected: a sentence of appendix A that still said "changes no
  meaning"; P1.9's stop rule, which could not fire; whether P1.9 waits for the probe U0 (it does not); what
  "the one before it" means in appendix C.
- **Approved** by the author on 2026-12-17 ("implement everything, then test on Haiku at low effort"), which is
  decision 0. One requirement added the same day: the first use after a fresh install is fluid (P1.10, F1).
- **Version 6**: this one.

## Appendix A. Traps and late failures

"Lines" are error lines in the logs (section 2.2). For the late failures (kind F) the first option is P3.1's when
the refusal is right for every program that reaches it, and otherwise waits for his yes (decision 9); for the others the author rules "keep" or "will change" (decision 5).

| # | Kind | Today | Seen | Options |
|---|---|---|---|---|
| T1 | F | `s[i]` on a String fails at run time (FLET2503) | The most frequent failure on the small tasks; 33 lines | Refuse it when compiling, with the fix; or make it work |
| T2 | C | `0..n` excludes `n`; Kotlin includes it, Rust excludes it | In the short text | Keep and teach; or add `..<` and `..=` and refuse a bare `..` |
| T3 | C | `substring(start, length)`; Kotlin, Java, JavaScript take `(start, end)` | In the short text; FLET3002, 97 lines | Keep and teach; or two names that cannot be confused |
| T4 | C | `"$x"` prints `$x`; Froglet interpolates `"${x}"` | In the short text | A warning when `$name` matches a name in scope |
| T5 | F | `map[k]` fails at run time on a missing key (FLET2502) | 4 (Sonnet); 35 lines | Keep; or refuse when the key cannot be proved present; or return `V?` |
| T6 | F | `"n=" + n` with a `var` fails at run time (FLET2001) | Writers' reports; 42 lines | Refuse it when compiling, with `str(n)`; or accept `String + anything` |
| T7 | F | An untyped lambda where `fun(Int): Int` is expected fails at run time (FLET2005, FLET2006) | 1 (Sonnet); 261 lines | Refuse it when compiling; or infer the parameter types |
| T8 | A | `xs = []` fails on a typed local; a field default wants `= []` and refuses `List<Int>()` (FLET1405) | 3 and 1; FLET1215 767 lines, FLET1405 272 | One rule for both places |
| T9 | A | A field needs `this.`; Kotlin and Java take the bare name | 2; it made a box rule misfire | A certain repair to `this.name` when the name is a field and no local has it; or accept the bare name |
| T10 | C | A Float prints without `.0` | In the short text | Keep and teach; or change printed output |

## Appendix B. What the writers of the examples looked for and did not find

Measured on the C# engine, to be measured again on the reference compiler. Each is a candidate under R1, to be
named in Froglet's own way. String: `split`, `lastIndexOf`, `trimStart`, `padStart`, `repeat`, `compareTo`, parsing
a number, a loop over characters. List: `insert`, `remove(value)`, `sorted`, `reversed`, `first`, `sortBy`,
`addAll`, `+`, `removeLast`. Map: `keys`, `values`, `getOrDefault`. Set: `union`, building from a list. Reported
as missing features, each to be checked: generic classes, methods in enums and records, match guards, tuples,
varargs, default methods in interfaces.

## Appendix C. Experiments on the author's machine

They use his machine, not his subscription (decision 7), and may start as soon as the blind suite exists. Each of
C1 to C5 continues only if it beats the best state reached before it (for C1, the state without it) on the
development judges, by the task-by-task rule of
section 7, and that is confirmed on the blind suite at the next checkpoint (R4). C6 to C8 have their own rules.

Within reach of one person with one graphics card: C1, C4, C5, C7. In between: C2. Parked, because they are
months of work or a service to run: C3, C6, C8.

- **C1. An open model writes Froglet** (Q5): the baseline for "not a very strong model" outside Claude.
- **C2. Writing held to the grammar.** For a model run locally one can refuse, token by token, whatever Froglet's
  grammar refuses. Froglet's parser is written by hand, so the grammar file is written by hand too, for the core
  of the syntax, and checked against the 402 examples, which it must all accept. For a model run at home, parse
  errors then become rare; in the logs, which are those of hosted models, they are a third of the error lines.
- **C3. Writing held to the members and types that exist.** The compiler says which members exist at the cursor
  and the model may write only those: the first error of the logs becomes impossible. Prior work on other
  languages: with such a monitor a model of 1.1 billion parameters compiled more often than a far larger one
  ([Monitor-Guided Decoding](https://arxiv.org/abs/2306.10763)); holding the writing to the types cut compile
  errors by more than half for models of 2 to 34 billion parameters
  ([Type-Constrained Code Generation](https://arxiv.org/abs/2504.09246)). The second was measured on TypeScript only and
  was a research team's work: Froglet would need its own checker of unfinished programs, written in Froglet.
  Parked.
- **C4. An open model adjusted on verified Froglet**, published with the language: a user's local model then
  knows Froglet with no text. Its data: the public corpus, and programs generated then verified by the compiler
  and by tests (R6).
- **C5. The local corrector**, after phase 3, on what still fails. It receives the lines a diagnostic points at,
  the diagnostic, and the members of the type involved (about 200 tokens), and returns those lines corrected
  (about 60). The compiler judges several candidates and keeps the first that passes; the correction is written to
  the file and shown as a diff; `frog` works without it. It continues only if it lowers the hosted tokens per
  solved task, or the rounds per depth task, by a tenth or more, within 2 GB of memory and 5 seconds per
  correction on the author's laptop.
- **C6. A report from users' machines**, off unless the user turns it on: error codes and the shape of messages,
  never source. The queue of P1.5 would then feed on every user's agents, not only the author's. It is a service
  to run (a server, rules of privacy, code in every user's `frog`): parked until the language is public and the
  author decides.
- **C7. A translator for a public benchmark.** [MultiPL-E](https://nuprl.github.io/MultiPL-E/new_language.html)
  takes a new language as a translator of its problems and a short script that runs them: anyone can then measure
  any model on Froglet.
- **C8. A loop that generates programs.** One round by hand, with the author's yes for its calls. It continues
  only if it gives him at least five proposals he accepts that the harvest (P1.5) had not already given.

Sizes for C5, none measured here:

| | Small specialised model | Small code model, adjusted |
|---|---|---|
| Parameters | 60 to 220 million | 0.5 to 1.5 billion |
| On disk | 60 to 250 MB *(guess)* | about 0.5 to 1.1 GB |
| Memory | under 1 GB *(guess)* | about 1.5 to 2 GB |
| Without a graphics card | under a second *(guess)* | a few seconds: 10 to 16 tokens a second reported on an i5 with 16 GB |

Sources: [Break-It-Fix-It](https://arxiv.org/abs/2106.06600v2) (a corrector trained with the compiler as judge
repaired 90.5 % of Python syntax errors and 71.7 % of C compile errors);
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
