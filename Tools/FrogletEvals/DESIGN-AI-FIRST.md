# Design: Froglet that a modest model writes right the first time

Date: 2026-12-16. Status: draft, waiting for the author's approval. Nothing in it is built.

Every figure below comes from `HANDOVER-froglet-evals.md` on this branch unless a line says otherwise. A sentence
marked *(projection)* or *(not measured)* is a guess to be replaced by a measure.

## 1. What the author wants, and why

Froglet is finished when people adopt it because their AI writes it correctly and cheaply. In the author's words
(2026-12-16, translated): the language should feed itself, a model should write it in one shot nearly everywhere
with almost no re-reading cost and without spending more tokens than for Python, and it should not take a very
strong model. The last layer of help should be a small local model that corrects code, not one that writes it, and
it must run on an ordinary laptop: 16 GB of RAM, no graphics card. That last point is a selling argument.

Two things the author said that bound the design:

- Froglet is not Kotlin with other names. It has its own rules (`match`, records, `init`, async, `pool`, actors,
  streams, stores) and it will keep changing. Models must learn those parts; nothing here translates another
  language into Froglet wholesale.
- The C# compiler is frozen. Every change goes into the tools written in Froglet.

## 2. What is measured today

One trial per line, graded by the C# engine in its sandbox. The pass rates and the tokens per solved task are those
of the two conditions that allow one answer (`kotlin-diff`, `skill`). When the compiler's messages go back to the
model for up to three rounds (`skill-check`), both models solve 88 %, at 4,535 and 5,338 tokens per solved task.

| | Froglet, 25 core tasks | Python, 20 twin tasks |
|---|---|---|
| Pass at the first answer, one-line system prompt only | Sonnet 4 %, Haiku 5.5 0 % | 100 %, 100 % |
| Pass at the first answer, with a text (`kotlin-diff` / `skill`) | Sonnet 76 / 64 %, Haiku 5.5 68 / 72 % | – |
| The same answers after the repair box (12 rules, no model call) | Sonnet 100 / 100 %, Haiku 5.5 92 / 92 % | – |
| Tokens per solved task | Sonnet 2,554 to 4,345; Haiku 5.5 3,650 to 4,353 | 1,094; 1,144 |
| Output tokens per attempt | Sonnet 323 to 359; Haiku 5.5 611 to 1,053 | 94; 123 |

- On tasks no rule was written from (`froglet-exam`, 15 tasks): 38 of 60 first answers pass, 57 of 60 after the box.
- On the wide suite (60 tasks, Haiku 5.5): 24 and 34 of 60 at the first answer, 36 and 46 after the box. In
  the stored run (35 and 45, before the checks of one task were corrected) 40 attempts still fail after the box: 29
  are one of 11 habits a rule or a line of text would fix, 2 are functions the language lacks, 4 are
  inconsistencies of the language, 3 are the model's own mistakes and 2 come from a defective task.
- Haiku 4.5, the weaker model, on all 200 attempts: 82 pass at the first answer and 108 after the box (Haiku 5.5:
  109 and 156). It passes 20 of 20 in Python. It writes 3 to 4.5 times the output tokens of Haiku 5.5.
- `kotlin-diff.md`, the short text, is 983 bytes (21 lines: 14 rules and one example), measured 2026-12-16.
- About 560 tokens of every call are added by Claude Code itself, in Python as in Froglet.

What these say:

1. The logic is not the problem: the same models solve the same tasks in Python every time.
2. Without a text a model does not even guess the family of the syntax. A text is necessary.
3. Most failures are a small number of habits, and a pass that calls no model already removes most of them.
4. The cost has three parts: the text (input tokens), the hesitation (output tokens, 3 to 9 times Python's) and
   the failed answers (24 to 36 % of first answers bought for nothing).

What they do not say: everything was graded by the frozen C# compiler. The agent working on branch
`fix/selfhost-gaps` reported on 2026-12-16 a comparison with the compiler written in Froglet (CCMEL on FletVm), on
81 of the 100 reference programs and 16 probes; its report was not re-run:

- 77 of the 81 give the same output on both. The other 4 are refused by CCMEL because `include std.*` is still
  served by C# code (FLETSH04). **The Froglet-written compiler cannot yet compile a program that uses a standard
  package**: that blocks grading with it, and it blocks async, streams, actors and the rest.
- The main failures exist on both: no `split` (FLET1213), `s[i]` failing at run time (FLET2503), the field default
  (FLET1405), a returned lambda (FLET2006). Only the comparison of two Strings with `<` is accepted by CCMEL and
  refused by C#.

So the list of failures above holds for the real language, as far as that report goes.

## 3. Goals, non-goals, anti-goals

Goals, each with its measure (section 8):

- G1. A model of Haiku's size writes a working Froglet program at the first answer on at least 95 % of tasks it has
  never fed a rule to.
- G2. Tokens per solved task within 1.2 times Python's on the twin tasks (today 2.3 to 4.0 times). Parity in raw
  tokens is out of reach: a text remains, and typed code is longer (replies of 363 to 445 characters against 247).
- G3. A weaker or older model loses little: Haiku 4.5 at 90 % or more.
- G4. The help works in any AI tool that can run a command or read a file of instructions, not in one product.
- G5. The system improves from the mistakes models make, with the author deciding only what changes the language.
- G6. The local corrector runs beside the developer's own tools on the laptop the author named (16 GB of RAM, no
  graphics card): it takes at most 2 GB of memory. Stretch: usable on 8 GB.

Non-goals:

- Turning Froglet into a dialect of Kotlin, or translating Kotlin or Python programs into Froglet.
- A local model that writes programs in place of the hosted one.
- Any change to the C# compiler or to the IL backend.
- Guiding a hosted model while it generates: not possible from outside.

Anti-goals, which would make the work a failure even with good scores:

- A repair that changes what a program does without anyone seeing it.
- A score inflated by rules written from the tasks that measure it.
- A specification where each thing has two official spellings.
- A scheduled job that spends the author's model subscription without his yes.
- A base install that needs a download of hundreds of megabytes or a graphics card.

## 4. Constraints

- No `.cs` file changes. New tools go in `Tools/FrogCliSelfHost`, `Tools/FletSelfHost`, `Tools/Ccmel`,
  `Tools/FletVm`, `Tools/FletLlvm`, in Froglet. The harness `frog-evals` and its box are C#: they stay as they are
  until ported, and may only be driven from outside (suites, conditions and profiles are data).
- A run that calls a hosted model needs the author's yes, with its size named. Nothing is scheduled by an agent.
- Model-written Froglet runs only in a sandbox (today: the C# engine with a short list of importable packages).
  Grading with the Froglet-written compiler must keep an equivalent fence, or run on the agents machine only.
- `froglet-exam` and the eight wide tasks close to it never feed a rule, an example or a line of text.
- No new dependency without a dated line in `SPEC.md`. No GPL code or model.
- The language changes. Whatever teaches it must be checked against the compiler at each change.

## 5. Approaches considered

1. **The language bends.** The compiler accepts what models write and gains the missing functions. No tool to
   install, works everywhere; but the language collects several ways to write each thing and cannot take them back.
2. **The language stays strict; a chain of correction surrounds it.** The language stays small; but the chain has
   to be wired into every AI tool, and it cannot fix a program that compiles and means something else.
3. **Each failure goes to the cheapest layer that settles it without risk.** Chosen by the author on 2026-12-16.
   It keeps the language under his control and sends to the local model only what nothing simpler settles.

Rejected: **the model writes Kotlin and a tool translates.** The author objected, and the short text supports him:
about half of its lines are constructs of Froglet's own, which a translator would never use, and a translator is a
second compiler to keep in step with a language that changes.

## 6. The design

### 6.1 Five kinds of distance

Every failure of a first answer is one of these. The kind decides the layer.

| Kind | What it is | Examples seen | Who can fix it |
|---|---|---|---|
| A. Spelling | The right idea under another language's name | `.size`, `Boolean`, `val`, `toLowerCase()`, `implements` | A repair that is certain |
| B. Gap | Something every language has and Froglet lacks | `split`, `.keys`, `removeLast` | The standard library |
| C. Trap | Text that compiles and means something else | `0..n`, `substring(a, b)`, `"$x"` | Only a decision on the language |
| D. Froglet's own | No other language writes it this way | `match`, `record … with`, `init`, `pool`, actors | Teaching |
| E. The model's mistake | Wrong logic or design | a method named like its field | Ordinary feedback |

### 6.2 The rule that sorts a failure

Asked in this order; the first yes wins.

1. Does the text compile today and do something other than what it means in the language it comes from? **Trap.**
   No tool may touch it: a tool cannot know which meaning was intended. The author decides (6.4).
2. Is it refused by the compiler, and does Froglet already have the same thing under another text, exactly one,
   with the meaning the original has in every language where it is valid? **Certain repair** (6.5). Froglet never
   gets a second name for something it has: `.size` where `.length` exists, `map.put(k, v)` where `map[k] = v`
   exists. If the repair needs to know a type or a scope to be safe, it lives in the compiler; if the text does not
   parse, it lives in a pass before the parser.
3. Is it a name for something Froglet does not have at all, with one meaning in every major language that has it?
   **Gap**: add it (6.3).
4. Is it refused by the compiler with a likely local fix, but more than one candidate? **The local corrector**
   (6.7), whose result is always shown.
5. Otherwise: **the message** (6.6). It costs the model tokens, so it comes last.

Two rules hold for every layer: a text that is valid Froglet is never rewritten, and every repair is followed by a
compile.

### 6.3 Gaps: add what everybody expects

The writers of the 402 usage examples listed what they looked for and did not find, as measured on the C# engine:
on String `split`, `lastIndexOf`, `trimStart`, `padStart`, `repeat`, `compareTo`, `<`, parsing a number, a loop over
characters; on List `insert`, `remove(value)`, `sorted`, `reversed`, `first`, `sortBy`, `addAll`, `+`,
`removeLast`; on Map `keys`, `values`, `put`, `getOrDefault`; on Set `union` and building from a list. They also
reported language features as missing (generic classes, methods in enums and records, match guards, tuples,
varargs, default methods in interfaces): each needs a second look on the Froglet-written compiler before anyone
believes it.

- Admission test: the same meaning in at least two of Kotlin, Java, Python, JavaScript, C#, and no clash with an
  existing member.
- Where: written in Froglet and compiled with every program if the language allows adding a method to an existing
  type from source; otherwise in each runtime that is not frozen (`Froglet/Native`, `Tools/FletVm`, the JavaScript
  runtime). No extension method was found in the `.flet` files of this branch (one search, 2026-12-16): the
  builder checks this first, because the C# engine cannot receive a new native method, and library authors need
  the same mechanism.
- Each addition arrives with a usage example in `suites/froglet-usage`.

### 6.4 Traps and inconsistencies: the author's decisions

These compile, or fail only when the program runs. No repair is possible. For each, the options are: align with
the majority meaning, refuse at compile time with the fix in the message, or keep it and pay for it in the text.

| # | Today | Seen | Suggested |
|---|---|---|---|
| T1 | `s[i]` on a String fails at run time (FLET2503) | The most frequent failure: 5 (Sonnet, core); 4 of the 5 failures of each model on the exam under `skill`; 9 (Haiku 5.5, wide); 14 uses by Haiku 4.5 on wide (replay log of that run, not in the handover) | Make it work, or refuse it when compiling |
| T2 | `0..n` excludes `n`; Kotlin includes it, Rust excludes it | In the short text | Add `..<` and `..=`; move existing code to `..<` with the formatter; then refuse a bare `..` |
| T3 | `substring(start, length)`; Kotlin, Java, JavaScript take `(start, end)` | In the short text; one trap per round on `strings-palindrome` | Two names that cannot be confused, and refuse the two-argument `substring` |
| T4 | `"$x"` prints `$x`; Froglet interpolates `"${x}"` | In the short text | A warning when `$name` matches a name in scope |
| T5 | `map[k]` fails at run time on a missing key (FLET2502) | 4 (Sonnet) | Decide between Python's meaning (as today) and Kotlin's (`V?`) |
| T6 | `"n=" + n` with a `var` fails at run time (FLET2001) | In the writers' reports | Accept `String + anything`, as Kotlin, Java, C# and JavaScript do |
| T7 | An untyped lambda passed where `fun(Int): Int` is expected fails at run time (FLET2005, FLET2006) | 1 (Sonnet), lambdas 0 of 4 on wide | Infer the parameter types from the expected type |
| T8 | `xs = []` fails on a typed local, and a field default wants `= []` and refuses `List<Int>()` (FLET1405) | 3 (Sonnet, the local form), 1 (wide, the field form) | One rule for both places |
| T9 | A field needs `this.`; Kotlin and Java take the bare name | 2 (exam, wide); it also made a box rule misfire | Accept the bare name of a field |
| T10 | A Float prints without `.0`: `2.0` shows `2` | In the short text | Decide; it changes printed output |

`-7 / 2` and `-7 % 2` give what Kotlin, Java and C give; only Python differs. Keep.

Each change to existing behaviour needs a formatter rule that moves existing Froglet code first, with the same
meaning before and after.

### 6.5 Certain repairs: the lenient layer

This is the repair box, moved into `frog` and given the compiler's knowledge.

- **A pass before the parser**, for a foreign word or sign inside text that is otherwise Froglet: `let` or `val`,
  `when` for `match`, `?:` for `??`. This is today's box (12 rules in `Repair/froglet-rules.json`), ported to
  Froglet. An answer written wholly in another language (what the models give when they have no text) is not
  repaired: past a small number of repairs in one file, `frog` stops, says that this is not Froglet, and names the
  command that prints the short text.
- **Repairs attached to diagnostics**, for text that parses and does not bind or type: `.size` on a List,
  `Boolean`, `toLowerCase()`, `map.put(k, v)`. The compiler knows the type of the receiver, so the repair cannot
  hit a user's own `size`. A diagnostic may carry a fix with a level. `certain`: exactly one candidate, by the rule
  of 6.2; applied as described below. `to check`: a likely fix among several; `check`, `run`, `build` and `test`
  never apply it, they print it with the message, and `frog fix` applies it on request and shows the diff. The
  defect found in `assignment-declares` (it declared a local where the field of the class was
  meant) came from a rule that could not see scopes; that rule moves here.
- **Library authors extend it.** An annotation on a function lists the names other languages give it
  (`add`, also known as `push`, `append`). The compiler never accepts those names; it uses them to repair when
  exactly one candidate fits and the call types afterwards. Otherwise they feed the message. This is what scales
  to many libraries: nobody maintains a central list.

How it behaves:

- `frog check`, `run`, `build` and `test` apply certain repairs in memory, compile, and print one line per repaired
  form: `repaired: .size -> .length (line 12)`. The file is not touched, so an agent's next edit of it still
  applies. That line is also how the model learns the form for the rest of its session, for about 15 tokens.
- `frog fmt` writes the canonical text. A project's check refuses a commit that is not canonical. The files a model
  reads later are canonical, and models imitate what they read.
- The specification keeps one spelling. The lenient forms are listed in one generated table, with a version.
- Safety checks, run on every change of a repair: it changes nothing in any valid Froglet file of the repository,
  and replayed on every stored model answer it never turns a pass into a fail.

### 6.6 Teaching Froglet's own constructs

What is Froglet's own must be learned. The aim is to teach each thing once, at the moment it is needed.

- **A short text, generated.** `frog brief` prints the current text for the installed compiler: Froglet's own core
  constructs and the traps not yet resolved, nothing a repair already covers. Each line is tied to a verified
  example, so a change of the language that breaks the example breaks the build until the line is updated.
  Target: under 150 tokens (today about 280, estimated from 983 bytes).
- **Written where every tool looks.** `frog new` and `frog init` write the text into the project's `AGENTS.md`
  and `CLAUDE.md`. No integration per product.
- **Specialised areas come on demand.** Async, `pool`, actors, streams, stores and plugins are not in the short
  text. `frog example <words>` returns the matching verified examples from `suites/froglet-usage` (402 today, each
  with the form not to write and the names other languages use). `frog doc <Type or package>` lists members with
  signatures. Both print few lines by design.
- **Messages that teach.** An unknown member lists the nearest real members of that type, with signatures, at most
  five. A foreign construct names the Froglet construct and shows a two-line example. `--format agent` prints one
  line per diagnostic.
- **An optional hook** for tools that have them (Claude Code: after each edit of a `.flet`, run `frog check` and
  return only what remains). It removes the round trip of asking for a check.

### 6.7 The local corrector

A model that receives a small window of code and a diagnostic and returns a replacement for that window. It does
not chat and does not write programs.

- **Input**: the lines the diagnostic points at with a few around them, the code and text of the diagnostic, and
  when relevant the members of the type involved. About 200 tokens. **Output**: the corrected window, about 60.
- **Guards**: the output must parse; the diagnostic must be gone and no new one may appear; only the window
  changes. The model proposes several candidates and the compiler picks the first that passes: the compiler is the
  judge, which is what lets a small model be useful. Its output can also be held to Froglet's grammar while it
  generates, because the model is local.
- **Always visible**: a correction of this kind is written to the file and shown as a short diff. It is never
  silent.
- **Optional**: `frog` works without it. It is a separate download.

Size and machine. Third-party figures, none measured here:

| | A. Small specialised model | B. Small code model, adjusted |
|---|---|---|
| Parameters | 60 to 220 million | 0.5 to 1.5 billion |
| On disk, compressed to 4 or 8 bits | 60 to 250 MB *(projection)* | about 0.5 to 1.1 GB |
| Memory | under 1 GB *(projection)* | about 1.5 to 2 GB |
| Without a graphics card | under a second per correction *(projection)* | 10 to 16 tokens a second reported on an i5 with 16 GB: a few seconds per correction *(projection)* |
| Pairs needed to train | tens of thousands *(projection)* | a few thousand *(projection)* |

- Start with B: it exists, it already knows the habits of Kotlin, Java and Python, and it can be tried with no
  training at all.
- Aim at A for what ships, once the loop (6.8) has produced enough pairs.
- Prior work: a corrector trained with the compiler as judge and no labelled data repaired 90.5 % of Python syntax
  errors and 71.7 % of C compile errors ([Break-It-Fix-It](https://arxiv.org/abs/2106.06600v2)); a model of 220
  million parameters matched one of 770 million on fixing code
  ([RAP-Gen](https://arxiv.org/pdf/2309.06057), about [TFix](https://proceedings.mlr.press/v139/berabi21a.html)).
  Speeds and sizes: [a test on an i5 without a graphics card](https://dev.to/ymir/how-i-tested-5-small-llms-on-a-weak-pc-intel-i5-no-gpu-and-found-a-winner-55cm),
  [a guide to models under 3 billion parameters](https://insiderllm.com/guides/best-models-under-3b-parameters/).
- **It may not be needed.** After 6.3 to 6.6, what remains may be mostly the model's own mistakes, which a
  corrector cannot fix. So it is built only if a trial with an existing model rescues at least a third of the
  failures that remain (section 7, step 5).
- The language changes: the corrector carries the version of the language it was trained for, and is retrained
  from the stored pairs by one command.

### 6.8 The loop that feeds the language

One command, started by the author (never scheduled by an agent), which by default uses a model that costs him
nothing: an open model on the home machine. Weak models make more mistakes, and those are the ones to collect.

1. **Tasks**: the suites, variations of them, and the verified examples turned into tasks.
2. **Write**: the model answers with the short text only.
3. **Chain**: certain repairs, corrector, compile, run the task's checks. Everything is recorded.
4. **Sort**: each failure is grouped by its first diagnostic and the shape of the text, then put through the rule
   of 6.2. A program that compiles and fails its checks is a suspected trap.
5. **Propose**: a report with, for each group, its count, three examples and the suggested layer.
6. **Decide**: a verified pair (wrong text, right text that compiles and passes) joins the corrector's training
   set and the examples without anyone's approval. Anything that changes the language, the library or the certain
   repairs waits for the author.
7. **Replay**: every accepted change is replayed on all stored answers, with no model call.
8. **Score**: first-answer pass rate and tokens per solved task against Python, per model.

A second source of pairs costs no model at all: take correct Froglet (the examples, the tools written in Froglet)
and break it with the reverse of the known habits (`.length` becomes `.size`). Break-It-Fix-It works this way.

A fifth of the loop's tasks, chosen by a hash of their name, never feed anything: they are its own exam.

The slow half of the loop is publication: the examples, the lenient table and the pairs go public, so the next
generation of models has seen Froglet.

## 7. Order of work

This is several projects. Each step ends with a replay of the stored answers (free) and, with the author's yes, a
fresh measure on tasks that fed nothing. Only the first two steps can be planned in detail today: the others
depend on what they show.

1. **Measure the real language.** Grade the suites with the Froglet-written `frog` and replay the 580 stored
   answers through it. No model call, and no new C#: the harness's `command` grader runs any program.
   - Base: branch `work/dec15-integration` on the forge (1da9f6da: the integration of 15 December with main merged
     in). `Tools/FrogCliSelfHost` is there, not on this branch. Steps 3 and 4 branch from it until the author
     merges it into main.
   - Blocker, checked on 2026-12-16 with the `frog` built from `feat/selfhost-cli` on 15 December: it accepts a
     program without a standard package and refuses `include std.math` (FLETSH04, "13 generated module provider(s),
     which run C# code"). Serving the standard packages from Froglet is the critical path of this step. Until it
     is done, step 2 and the three trials below run on the C# grader, and nothing of steps 3 and 4 can be measured.
   - A new suite written blind is added here: about 60 tasks, by writers who see no rule and no stored answer.
     Once step 2 has read every stored answer, only the 15 exam tasks would be left to judge the goals, and one
     task is 7 % of 15.
2. **Sort the failures.** Put every failing stored answer through the rule of 6.2, the exam's answers excepted
   (only their scores are read). Output: one table with counts
   per kind and per layer. This is the backlog of everything below. No model call.
3. **The language pass**: the author's decisions of 6.4, the gaps of 6.3, in the Froglet-written compiler.
4. **The lenient layer and the teaching** (6.5, 6.6) in `Tools/FrogCliSelfHost`.
5. **The corrector's trial**: an existing local model on the failures that remain, no training. Then build or drop.
6. **The loop** (6.8).
7. **Publication.**

Three trials are cheap and can run beside steps 1 and 2:

- Does telling the model that spelling slips are repaired reduce its output tokens? One condition, 100 calls.
- Do examples fetched by keyword raise the first-answer pass rate on the exam and the wide suite? 150 calls.
- How low can the model go? An open model of about 7 billion parameters on the 100 tasks, on the home machine.

## 8. Measures

A first answer is one call to the model. Whatever calls no hosted model may run after it: certain repairs, then the
local corrector. No message goes back to the model. M1 and M2 are reported in three columns (as written, after
certain repairs, after the corrector) and their targets are for the last one. They are measured on the exam and on
the blind suite of step 1.

The tools of 6.6 that a model calls (`frog example`, `frog doc`, the hook) help only a model that works in several
turns, which today's harness does not run. M8 measures them, with a driver outside the C# harness, on the agents
machine only.

Steps are judged by replays, which are free. A fresh measure is asked once per step, with the author's yes: at most
100 tasks, one condition, three trials (300 calls).

| | Measure | Today | Target |
|---|---|---|---|
| M1 | First-answer pass rate with the short text and the chain, on tasks that fed nothing (Haiku 5.5) | 93 % on the exam with the `skill` or `kotlin-diff` text and the box (28 of 30); 68 % on wide (82 of 120) | 95 % |
| M2 | The same for Haiku 4.5 | 54 % on all 200 attempts (108) | 90 % |
| M3 | Tokens per solved task, divided by Python's on the twin tasks | 2.3 to 4.0 (Sonnet), 3.2 to 3.8 (Haiku 5.5) | 1.2 |
| M4 | Size of the text every call carries | about 280 tokens *(estimate)* | under 150 |
| M5 | Programs that compile and give a wrong result | not counted yet | counted, then near Python's |
| M6 | Passes turned into fails by a repair, on all stored answers | 0 with the 12 rules | 0, always |
| M7 | The corrector on the reference laptop: memory, seconds per correction | *(not measured)* | 1 GB and 1 s (A); 2 GB and 5 s (B) |
| M8 | Tokens a tool-using agent spends in an empty project until the task's checks pass, divided by Python's | *(not measured)* | 1.2 |

One trial per figure does not separate two results that are close: three trials before any claim is published.

## 9. Open decisions (the author's)

1. Each line of the table in 6.4.
2. Whether a lenient form may ever enter the specification as a second official spelling. This design says no.
3. The reference laptop for M7; which machine runs the open models of the loop and of the trials (the home
   graphics card, or the agents machine on its processors alone); whether that card may train the corrector.
4. Which open models are acceptable for the loop and the corrector (licence: no GPL; to check before shipping).
5. When the loop may run, and whether it may ever use a hosted model.
6. What is published, and where.
7. Serving the standard packages from Froglet: the first work of this plan, or separate work this plan waits for.
8. When the Froglet-written `frog` replaces the C# one for users. Until then nothing of 6.3 to 6.6 reaches anybody.

## 10. Left to the builder

- The format of a repair attached to a diagnostic, and of the annotation for other languages' names.
- How `frog` talks to the local model (a library, or a small process kept warm), under the dependency rule.
- The fence around model-written Froglet when the Froglet-written compiler grades.
- The exact output of `frog example`, `frog doc` and `--format agent`, kept as short as a model needs.
- The shape of the failure table of step 2.

## 11. Calls made in this document, to check while reading

- Froglet never gets a second name for what it already has: a spelling is repaired, not added (6.2).
- Certain repairs are applied in memory and the file is left alone; only `frog fmt` writes (6.5).
- An answer written wholly in another language is refused, not repaired (6.5).
- A first answer may be followed by anything that calls no hosted model (8).
- A blind suite of about 60 tasks is written before anything changes (7, step 1).
- One fresh measure per step, of at most 300 calls (8).
- This file sits in `Tools/FrogletEvals/` because that folder is this branch's scope; it concerns the whole
  language and may move once the plan has its own task.

## 12. Not verified while writing this

- The comparison of the two compilers: reported by another agent on 81 programs, not re-run; 19 programs were not
  compared.
- Whether the language can add a method to an existing type from source.
- Every figure of the corrector's table, and the licences of the candidate models.
- That a shorter text, or telling the model about repairs, reduces its output tokens: a hypothesis.
- What MoonBit measures on its side; its tools were described earlier in this work from memory.

## 13. Weak points, limits and drifts

Written on 2026-12-16 after the author's objections: this design covers the surface of the language only, and he
asked where it is solid and where it is not.

### What holds

- The diagnosis is measured: the logic is right (Python passes everywhere), the failures are few in kind, and a
  pass that calls no model lifted 38 of 60 to 57 of 60 on tasks no rule was written from.
- The two rules of every repair: valid Froglet is never rewritten, and a compile follows.
- Traps are named as what no tool can fix, and left to the author.
- Repairs that need a type or a scope sit in the compiler: this answers the one defect the box showed.
- Steps 1 and 2 call no model, and the corrector is built only if a trial earns it.

### What is fragile

1. **Surface only.** The 100 tasks are single files of a few dozen lines. Nothing is measured on a project with
   several files, on packages, on async under real use, on `pool`, actors, stores, plugins, the interface, native
   builds or permissions. There the model has no habit to repair: it does not know the thing exists. Section 6.6 is
   a sketch for that, not a design. The targets of section 8 say nothing about it.
2. **The token target rests on a guess.** G2 needs the output tokens to fall, and nothing shows that a shorter text
   or a lenient compiler makes a model deliberate less. Haiku 4.5 writes 2,000 to 7,400 output tokens per attempt;
   no repair touches that.
3. **The ratio to Python is flattered.** About 560 tokens of every call are Claude Code's own. With that share
   removed (a calculation from the handover's figures, not a measure), a solved Froglet task costs about 3.4 to 6.5
   times Python's, not 2.3 to 4.
4. **Small samples.** One trial per figure; 15 exam tasks; one family of models. 28 of 30 does not tell 95 % from
   80 %. Every rule comes from Claude's mistakes: G4 (any AI tool) is not supported by any measure.
5. **"Certain" will sometimes be wrong.** A repair assumes which language the model had in mind. The box already
   read a Kotlin habit as a Python one. M6 only sees a harm on a task that has checks; real code has none.
6. **Repairing in memory was this document's call, not a finding.** It leaves on disk a file that is not Froglet:
   other tools and readers see invalid code, the model keeps writing the form, and the lenient table becomes a
   second dialect whatever the specification says. To be settled by a measure against writing the file.
7. **The critical path is someone else's large job.** Nothing of steps 3 and 4 can land or be measured before the
   standard packages are served from Froglet (13 providers in C#). Its size is unknown.
8. **Changing `..` or `substring` touches every existing Froglet program**, the compiler written in Froglet
   included, and the notes and skills of every agent that learned today's meaning.
9. **The corrector may not pay.** One round of the compiler's messages already takes the models from 72 to 76 %
   up to 88 %. The corrector must beat that round in cost, while adding a download, a training set and a retraining
   at each change of the language. Its selling argument is stronger than its measured benefit, which is nil today.
10. **The loop can fool itself.** Its own exam comes from the same generator as its tasks. An open model's mistakes
    are not those of the models people use. Rules only pile up: nothing retires one.

### What it cannot do even if it works

- Make a model know what it has never seen. Beyond the surface a model must look things up, and that costs tokens:
  the fair comparison there is an unfamiliar library in Python, not Python's core.
- Fix a wrong idea, or guarantee what a repaired program means.
- Hold when the models change: each generation brings other habits, and a target tied to one model ages with it.
- Win adoption alone. Public code that the next models are trained on is the slowest lever and probably the
  strongest; this design puts it last, and its delay is the longest.

### Drifts to watch

- Froglet becomes Kotlin through many small yeses, each reasonable.
- Two dialects: what models write and what the specification says; code that compiles only through `frog`.
- The score is optimised instead of the use: rules shaped by the families of tasks that measure them.
- Rules accumulate, one misfires in a real project, and trust is lost: one silent wrong repair costs more than a
  hundred saved retries.
- The tooling becomes the product, while the blockers are in the language and in its self-hosting.
- Fresh measures multiply: 300 calls a step, times models, times trials, on the author's subscription.
- Model-written code is published unreviewed and the next models learn from it.

### What to change before approving

1. Add the missing half: measure depth with a tool-using agent on real tasks, and read where agents already got
   lost: 589 of the 1,128 session logs of the coding agents on the author's PC mention a Froglet diagnostic code
   (counted 2026-12-16, content not read).
2. Publish early, beside step 1: it has the longest delay and needs no code.
3. Test the guess of point 2 first: it is 100 calls and G2 depends on it.
4. Settle memory against disk by a measure, and add a strict mode, the default outside an agent's session, where
   no lenient form is accepted.
5. Write down what Froglet will never align, and give every lenient rule an entry bar (seen with at least two
   families of models) and an expiry.
6. Report the ratio to Python without the fixed share, over three trials, on a blind suite of 60 tasks or more.
7. Size the work on the standard packages before committing to steps 3 and 4.
8. Treat the corrector and the loop as experiments with a stop rule, not as steps.
