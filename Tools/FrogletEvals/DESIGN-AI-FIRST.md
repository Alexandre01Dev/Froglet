# Plan: Froglet that an AI writes well, on the surface and in depth

Date: 2026-12-16. Version 2 (section 13 says what changed since version 1). Status: draft for the author.
Nothing in it is built.

Figures come from `HANDOVER-froglet-evals.md` on this branch, or from the command named beside them. A sentence
marked *(guess)* or *(not measured)* is to be replaced by a measure.

## 1. Aim

Froglet is finished when people adopt it because their AI writes it correctly and cheaply. The author's words
(2026-12-16, translated): the language should feed itself; a model should write it in one shot nearly everywhere,
with almost no re-reading cost and no more tokens than for Python; it should not take a very strong model; the last
layer of help would be a small local model that corrects code, on a laptop with 16 GB of RAM and no graphics card.

He also said: Froglet is not Kotlin with other names, it has its own rules and it changes; and repairing spellings
only treats the surface of the language: on everything else a model will be lost.

So there are two regimes, with two different aims:

- **Surface**: one file, the core of the language. A model already knows how to do this in other languages.
  Aim: right at the first answer, at a cost near Python's.
- **Depth**: a real project. Several files, packages, async, `pool`, actors, stores, plugins, the interface,
  native builds, permissions. No model knows these in advance. Aim: it finds out quickly and is never lost: few
  rounds, short lookups, and every refusal states the rule.

## 2. What is known

### 2.1 Surface: 100 single-file tasks, measured

One trial per line, graded by the C# engine in its sandbox.

| | Froglet | Python twin |
|---|---|---|
| First answer passes, one-line system prompt only (25 tasks) | Sonnet 4 %, Haiku 5.5 0 % | 100 % |
| First answer passes, with a text (`kotlin-diff` / `skill`) | Sonnet 76 / 64 %, Haiku 5.5 68 / 72 % | – |
| The same after the repair box (12 rules written from these answers) | Sonnet 100 / 100 %, Haiku 5.5 92 / 92 % | – |
| Solved when the compiler's messages go back for up to 3 rounds | 88 % for both | – |
| Exam, 15 tasks no rule was written from: first answer, then box | 38 of 60, then 57 of 60 | – |
| Wide, 60 tasks, Haiku 5.5: first answer, then box | 24 and 34, then 36 and 46 | – |
| Haiku 4.5, all 200 attempts: first answer, then box | 82, then 108 | 20 of 20 |
| Tokens per solved task | 2,554 to 4,353 | 1,094 to 1,144 |
| Output tokens per attempt | Sonnet 323 to 359; Haiku 5.5 611 to 1,053; Haiku 4.5 1,963 to 7,360 | 94 to 123 |

- A solved Froglet task costs 2.3 to 4.0 times a Python one. About 560 tokens of every call are Claude Code's own;
  with that share removed (a calculation, not a measure) the ratio is about 3.4 to 6.5.
- The failures are few in kind: of 40 attempts still failing on the wide suite after the box, 29 are one of 11
  habits, 2 are missing functions, 4 are inconsistencies of the language, 3 are the model's own mistakes.

### 2.2 Depth: a first look at what agents already did

The author's coding agents have written real Froglet for months. Their session logs are on his PC: 1,128 files,
10.6 GB (105 from Codex, 1,023 from Claude Code). Counted on 2026-12-16 with `grep` on the pattern
`error FLET…: `, without reading the sessions:

- 278 sessions contain at least one compiler error line; 21,642 such lines; 336 different codes; 20 codes make 71 %
  of the lines.
- By family: names, members and types (FLET12xx) 35 %; parsing (11xx) 33 %; classes (14xx) 8 %; run time (20xx)
  6 %; the web backend (FLETJS) 4 %; modules (13xx) 3 %; the interface markup (19xx) 2 %.
- Codes that the small tasks cannot show: `try`, `catch` and `throw` not in the web build (FLETJS002, 424 lines);
  a module that cannot be read (FLET1302, 415); a `.fletx` file that does not declare its component (FLET2010,
  256); a Future that failed and nobody awaited (FLET2032, 158); `join` not in the web build (FLETJS007, 147); an
  extern declaration that does not match its symbol (FLET1856, 90).
- Codes the small tasks do show, again: an unknown property (FLET1213, 2,101), `List<Any>` given to a typed list
  (FLET1215, 767), an unknown function such as `parseInt` (FLET1204, 371), no `insert` on a List (FLET1218, 344),
  the field default (FLET1405, 272), `substring` out of bounds (FLET3002, 97).

What this count is not: a line is not a mistake (the same error is printed at each rebuild; the compiler's own
tests expect errors; sessions quote errors when discussing them). A mistake that compiles leaves no line. The cost
of each error is unknown. Step 0.2 does the real reading.

### 2.3 The tools written in Froglet

- The `frog` command exists in Froglet (`Tools/FrogCliSelfHost`), on branch `work/dec15-integration` (1da9f6da on
  the forge), not on main.
- Checked on 2026-12-16 with the binary built from `feat/selfhost-cli` on 15 December: it accepts a program without
  a standard package and refuses `include std.math` (FLETSH04: the standard packages are served by 13 "generated
  module providers", C# code that produces Froglet source). **No program that uses a standard package compiles
  without C# today.** Nothing in this plan ships before that is lifted.
- Another agent compared the two compilers on 81 of the 100 reference programs (its report, not re-run): 77 give
  the same output, the other 4 hit this refusal. `split`, `s[i]`, the field default and the returned lambda fail
  on both. So the surface failures hold for the real language.

### 2.4 Not known

- Whether a shorter text, or a compiler that forgives spellings, makes a model deliberate less. The token aim
  depends on it.
- Anything about models that are not Claude.
- Where agents are really lost in depth, and what it costs them.
- The size of the work on the standard packages.

## 3. Rules of the plan

- R1. **Froglet stays Froglet.** The author keeps a written list of what will never be aligned with another
  language. No step may propose a change against it.
- R2. **A repair never touches valid Froglet, and a compile follows every repair.**
- R3. **Strict by default.** Forgiving a spelling is a mode an agent asks for. Outside it, and in every commit, only
  canonical Froglet is accepted. There is one dialect.
- R4. **Measure before building.** Every step names the result that would stop it.
- R5. **Nothing is learned from what judges.** The exam, the blind suite and the depth tasks feed no rule, no
  example and no line of text.
- R6. **A change to the language needs evidence and the author's yes**: seen with two families of models, or in at
  least ten separate sessions of the logs.
- R7. **A forgiving rule has an entry bar (the same as R6) and an expiry**: unused for a year, it goes.
- R8. **No C#. A run that calls a hosted model needs the author's yes with its size. Nothing is scheduled.**
- R9. **Only reviewed code is published.** Nothing a model wrote goes public unread.
- R10. **The logs are the author's private data.** Scripts take counts, codes and lengths out of them. Excerpts of
  code stay in a folder outside the repository, and nothing from a log is published or sent to a model.

## 4. Sorting a failure

| Kind | What it is | Example | Remedy |
|---|---|---|---|
| A. Spelling | Right idea, another language's name for something Froglet has | `.size`, `Boolean`, `val` | A certain repair, in the forgiving mode |
| B. Gap | Something every language has and Froglet lacks | `split`, `insert` | Add it |
| C. Trap | Compiles, or fails only when running, and means something else | `0..n`, `substring(a, b)`, `s[i]` | A decision on the language |
| D. Own construct | Froglet writes it its own way | `match`, `record … with`, `init` | Teach: text, example, message |
| E. Unknown feature | The model does not know it exists, so it invents or avoids it | `pool`, a store, a plugin | Lookup, scaffold, message that names it |
| F. Rule misread | The rule of a deep feature is broken | a Future nobody awaits, copy control, a permission | The compiler refuses and states the rule |
| G. Project mechanics | Files, modules, manifests, build | a module that cannot be read | Scaffold, `frog doctor`, message with the fix |
| H. Backend gap | Valid Froglet that one backend refuses | `try` in the web build | Close the gap, or say it when compiling |
| I. The model's mistake | Wrong logic or design | | Ordinary feedback |

Order of the questions, first yes wins:

1. Valid Froglet that means something else than in the language it comes from? **C.** No tool may touch it.
2. Valid Froglet that one backend refuses? **H.**
3. Refused, and Froglet has the same thing under exactly one other text? **A.** Froglet never gets a second name
   for what it has. A repair that needs a type or a scope lives in the compiler.
4. A name for something Froglet lacks, with one meaning in every major language? **B.**
5. A construct or a feature of Froglet's own? **D, E or F**, by whether the model wrote it wrongly, did not use it,
   or broke its rule.
6. About files, modules or the build? **G.** Otherwise **I.**

## 5. The work

Six tracks. Tracks 0, 1 and S can start today. Each step has an output and a stop rule.

### Track 0: evidence. No model call, no blocker.

- **0.1 Sort the stored answers.** Every failing answer among the 580 stored (the exam's excepted) gets a kind
  from section 4. Output: a table of counts per kind and per form. Check: two sorters, working apart, agree on at
  least 45 of a sample of 50; otherwise the kinds are redefined.
- **0.2 Read the logs.** A script cuts each session into episodes: from the first failing check of a file to the
  next passing one. For each episode: its codes, its number of rounds, whether the same code repeats. Lines from
  the compiler's own tests are excluded. Output: a table by area (core, modules, async, interface, native,
  backends) of episodes, rounds and repeated codes, and the 30 longest episodes read one by one and sorted with
  section 4. This is the map of where agents are lost. Stop rule: if nine in ten episodes end in one round, depth
  is not the problem this plan thinks it is, and tracks 3 and 4 shrink to the surface.
- **0.3 Size the standard packages.** List the 13 providers; print the Froglet source each one generates (running
  the existing host is not editing it); list the native functions each needs and which of them the Froglet VM and
  the C runtime already have. Output: one table and an estimate per package. This decides track S.
- **0.4 Write the judges.** A blind surface suite of 60 tasks, and 15 to 20 depth tasks: small projects with
  tests, one per area (several files, a package, an async pipeline, `pool`, actors, a store with a plugin, a
  `.fletx` screen, an extern function, a permission). Written by writers who see no rule and no stored answer;
  every reference solution passes its tests. Depth tasks that need a standard package are graded by the C# engine
  until track S is done.

### Track 1: publication. No code; the author's decisions first.

- **1.1 Decide** what is public and where: the book (`Site/`), the 402 usage examples, canonical programs.
- **1.2 Review and publish** (R9), with one command that rebuilds the public copy from the repository.
- Why early: the next generation of models can only know what is public before its training ends, and that delay
  is the longest in this plan *(guess: 6 to 18 months)*. No stop rule: the cost is small and the effect cannot be
  measured before then.

### Track S: the standard packages served from Froglet. The critical path.

- **S.1** is step 0.3. **S.2**: one package at a time, the most used first (the order comes from 0.2 and from
  the usage examples), each with the examples of `suites/froglet-usage` as its test.
- Done when the 100 reference programs and the 402 examples give the same output on the Froglet-written `frog` as
  on the C# engine.
- Whether this is part of this plan is the author's first decision. The plan assumes yes: without it tracks 3 and
  4 reach nobody.

### Track 2: cheap trials. Each needs the author's yes.

| Trial | Question | Size | Decides |
|---|---|---|---|
| 2.1 | Does telling the model that spellings are forgiven lower its output tokens? | 100 calls, Haiku 5.5 | Whether the token aim is reachable |
| 2.2 | Do examples fetched by keyword raise the first-answer pass rate? | 150 calls | Whether `frog example` is worth building |
| 2.3 | Do the same habits appear with another family of models? | 100 calls, with access the author provides | Whether rules written from Claude carry over (R6) |
| 2.4 | A tool-using agent on the depth tasks, with nothing added | 15 to 20 sessions *(guess: 20 to 40 calls each)* | The depth baseline |

A trial is run three times before its figure is used in a claim.

### Track 3: the language. The author's decisions, on the evidence of track 0.

- **3.1** The list of R1.
- **3.2** The traps (appendix A), each with its count from 0.1 and 0.2.
- **3.3** The gaps (appendix B), each admitted only if it has one meaning in two major languages.
- **3.4** The backend gaps: a table, built by tests, of what each backend accepts; for each gap, close it or
  refuse it when compiling with the backend named.
- **3.5** The deep rules that are checked only when running (kind F): each one moved to a compile-time refusal
  where that is possible, the most frequent in 0.2 first.
- Every change of existing behaviour ships with a formatter rule that moves existing code with the same meaning,
  and the compiler written in Froglet must compile itself to the same result before and after.

### Track 4: `frog` for agents, in `Tools/FrogCliSelfHost`. After S, in this order.

- **4.1 Messages first.** They work in strict mode and cannot change a program. An unknown member lists the
  nearest real members with signatures, five at most. A foreign construct names Froglet's and shows two lines. A
  deep rule is stated in the message. `--format agent` prints one line per diagnostic. Order of work: the 20 codes
  that make 71 % of the lines in the logs.
- **4.2 Lookup.** `frog example <words>` over the verified examples, `frog doc <type or package>`, and
  `frog brief`, the short text, generated: each line tied to a verified example, so a change of the language
  that breaks the example breaks the build.
- **4.3 Scaffolds.** `frog new --template <area>` writes a small canonical project per deep area. Models imitate
  the code they find in a project.
- **4.4 The forgiving mode** (R3): the box ported to Froglet, and repairs attached to diagnostics with a level,
  `certain` or `to check`. In this mode `frog` rewrites the file, compiles, and prints one line per repair. Only
  `certain` repairs are applied. Whether to rewrite the file or to repair in memory is settled by a trial with a
  tool-using agent.
- **4.5 Optional**: a hook for tools that have them, and agent instruction files written on request.

Each step is judged by a replay of the stored answers (free), then by the blind suite and the depth tasks.

### Track 5: two experiments, each with a stop rule

- **5.1 The local corrector.** First a trial with an existing open model and no training, on the failures that
  remain after track 4. It continues only if it rescues a third of them **and** costs less per rescued task than
  sending the compiler's messages back to the hosted model once, which already takes the models from 72 to 76 % up
  to 88 %. Sizes and machine: appendix C.
- **5.2 The loop.** One round by hand first: an open model writes, the chain runs, the failures are sorted, a
  report proposes. It continues only if the round gives the author at least five proposals he accepts.

## 6. Order

- **Today, with no blocker**: 0.1, 0.2, 0.3, 0.4, 1.1.
- **With the author's yes**: 2.1, 2.2, 2.4; 1.2.
- **Critical path**: 0.3, then S, then 4.1 to 4.4. Track 3 runs beside S, decided as the evidence arrives.
- **Last, if earned**: 5.1, 5.2.

If S turns out too large, the plan still gives: the map of failures, the judges, the public corpus and the
language decisions. What it cannot give without S is anything a user's agent runs.

## 7. Measures

Surface, on the exam and the blind suite. A first answer is one call to the model; whatever calls no hosted model
may run after it; no message goes back.

| | Measure | Today | Aim |
|---|---|---|---|
| S1 | First answer passes, Haiku 5.5 | 93 % on the exam (28 of 30), 68 % on wide | 95 % |
| S2 | The same, Haiku 4.5 | 54 % over 200 attempts | 90 % |
| S3 | Tokens per solved task, divided by Python's, with and without Claude Code's fixed share | 2.3 to 4.0; about 3.4 to 6.5 | 1.2; about 1.4. Provisional until trial 2.1 |
| S4 | Programs that compile and give a wrong result | not counted | counted, then near Python's |

Depth, on the depth tasks, with a tool-using agent. No aim before the baseline of trial 2.4.

| | Measure |
|---|---|
| D1 | Rounds of check until the tests pass |
| D2 | Tokens until the tests pass |
| D3 | Lost episodes: three failing checks in a row on the same code |
| D4 | Lookups made, and tokens they returned |

Health, watched at every step.

| | Measure | Bound |
|---|---|---|
| H1 | Passes turned into fails by a repair, over all stored answers and all valid Froglet in the repository | 0 |
| H2 | Forgiving rules: how many, and uses of each in the last replay | each rule earns its place (R7) |
| H3 | Changes against the list of R1 | 0 |
| H4 | Hosted-model calls spent, per step | named before, counted after |

## 8. Decisions for the author, most blocking first

1. Is serving the standard packages from Froglet part of this plan?
2. What is public, and where (1.1)?
3. The list of what Froglet never aligns (R1).
4. The trials of track 2: which, and when.
5. The traps of appendix A, once 0.1 and 0.2 have put counts on them.
6. Another family of models for trial 2.3: which, and with what access.
7. Which machine runs open models for track 5.
8. When the Froglet-written `frog` replaces the C# one for users.

## 9. Drifts, and what guards against each

| Drift | Guard | Signal |
|---|---|---|
| Froglet becomes Kotlin through small yeses | R1, R6 | H3 |
| Two dialects | R3: strict by default, canonical commits | a file that compiles only in the forgiving mode |
| The score is optimised, not the use | R5; the depth measures | S1 rises while D1 and D2 do not move |
| Rules pile up and one misfires | R2, R7, H1 | H2 grows; any H1 above 0 |
| The tooling becomes the product | Track S is the critical path; track 5 has stop rules | S not moving while other tracks do |
| Calls multiply | R8, H4 | H4 above what was named |
| Models learn from model-written code | R9 | – |
| The logs leak | R10 | an excerpt in the repository |

## 10. Limits, even if all of it works

- A model cannot know what it has never seen. In depth it must look things up, and that costs tokens; the fair
  comparison there is an unfamiliar library in Python.
- No repair guarantees what a program means.
- Each generation of models brings other habits; an aim tied to one model ages with it.
- Adoption is not won by this alone.

## 11. Not verified

- The comparison of the two compilers: another agent's report, on 81 programs.
- Whether the language can add a method to an existing type from source (no such method was found in the `.flet`
  files of this branch, one search).
- Every figure of appendix C, and the licences of the candidate models.
- The reading of section 2.2 beyond the counts.
- What MoonBit measures on its side.

## 12. Left to the builder

The format of a repair and of an alias annotation; how `frog` talks to a local model; the fence around
model-written Froglet when the Froglet-written compiler grades; the exact output of the lookup commands; the script
of 0.2.

## 13. History

- **Version 1** (18adf25d): five kinds of failure, one layer each, a local corrector, a loop. Reviewed by a
  builder: nine questions, seven wrong figures, four contradictions, all corrected.
- **The author's objections** (2026-12-16): no translation from Kotlin, Froglet has its own rules and changes;
  and all of version 1 treats only the surface.
- **Self-review** (336be2bf): ten weak points. The token ratio was flattered by a fixed share; the token aim rests
  on a guess; samples are small and only Claude was measured; repairing in memory was a choice, not a finding; the
  standard packages block everything; the corrector may not pay; the loop can fool itself.
- **Version 2** (this one): two regimes; a first count of the agents' logs; nine kinds of failure, four of them
  for depth; ten rules that guard against the drifts; six tracks with stop rules; publication moved first; the
  standard packages named as the critical path; the corrector and the loop demoted to experiments; depth measures
  added; the forgiving mode made opt-in.

## Appendix A. Traps and inconsistencies

| # | Today | Seen | Suggested |
|---|---|---|---|
| T1 | `s[i]` on a String fails at run time (FLET2503) | The most frequent failure of the three models on the small tasks; 33 lines in the logs | Make it work, or refuse it when compiling |
| T2 | `0..n` excludes `n`; Kotlin includes it, Rust excludes it | In the short text | Add `..<` and `..=`; move existing code to `..<`; then refuse a bare `..` |
| T3 | `substring(start, length)`; Kotlin, Java, JavaScript take `(start, end)` | In the short text; FLET3002, 97 lines in the logs | Two names that cannot be confused |
| T4 | `"$x"` prints `$x`; Froglet interpolates `"${x}"` | In the short text | A warning when `$name` matches a name in scope |
| T5 | `map[k]` fails at run time on a missing key (FLET2502) | 4 (Sonnet); 35 lines in the logs | Python's meaning (today) or Kotlin's (`V?`) |
| T6 | `"n=" + n` with a `var` fails at run time (FLET2001) | Writers' reports; 42 lines in the logs | Accept `String + anything` |
| T7 | An untyped lambda where `fun(Int): Int` is expected fails at run time (FLET2005, FLET2006) | 1 (Sonnet); 261 lines in the logs | Infer the parameter types |
| T8 | `xs = []` fails on a typed local; a field default wants `= []` and refuses `List<Int>()` (FLET1405) | 3 and 1; FLET1215 767 lines, FLET1405 272 lines in the logs | One rule for both places |
| T9 | A field needs `this.`; Kotlin and Java take the bare name | 2; it made a box rule misfire | Accept the bare name of a field |
| T10 | A Float prints without `.0` | In the short text | Decide; it changes printed output |

## Appendix B. What the writers of the examples looked for and did not find

Measured on the C# engine, to be measured again on the Froglet-written compiler. String: `split`, `lastIndexOf`,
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

Bound for the author's laptop (16 GB, no graphics card): 2 GB of memory at most. Sources, none measured here:
[Break-It-Fix-It](https://arxiv.org/abs/2106.06600v2) (a corrector trained with the compiler as judge repaired
90.5 % of Python syntax errors and 71.7 % of C compile errors);
[RAP-Gen](https://arxiv.org/pdf/2309.06057) (220 million parameters matched 770 million on fixing code);
[a test on an i5 without a graphics card](https://dev.to/ymir/how-i-tested-5-small-llms-on-a-weak-pc-intel-i5-no-gpu-and-found-a-winner-55cm);
[a guide to models under 3 billion parameters](https://insiderllm.com/guides/best-models-under-3b-parameters/).
