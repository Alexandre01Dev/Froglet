# froglet-usage

402 short usage examples of Froglet, written on 2026-12-16. They are for an AI agent, or a person, to look up by
need ("how do I iterate a map?"), and for publication. They are not an exam and are not meant to be run with a
model: the suite format is only the vehicle that lets `verify` prove each one.

## One example = one folder `tasks/<area>-<slug>/`

- `prompt.md`:
  - the question, as an agent would ask it;
  - one or two sentences: what the example shows and the one thing to remember;
  - `Signatures:` — for an example that uses a package, the signatures it uses, copied from the package's source;
  - `Output:` — the exact output of the example;
  - `Not:` — the form not to write, with what the engine answers to it;
  - `Keywords:` — words to search, including the names other languages give to the same thing.
- `solution.flet`: the example, as a reader should see it.
- `driver.flet`: only where the example is a set of declarations that something has to call (200 of the 402). The
  other examples print by themselves and have no driver: the grader then compares their whole output.
- `wrong-<habit>.flet`: the same example written from the habit of another language.

## What `verify` proves, and what it does not

```powershell
dotnet Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll verify --suite Tools/FrogletEvals/suites/froglet-usage
```

It runs every example and proves that every wrong form fails, so an example that stops working breaks the check
instead of misleading a reader. Last result, on Linux: `froglet-usage: 402 tasks verified, 8 conditions.`

- **Every `wrong-*.flet` compiles.** `verify` refuses a wrong form that does not compile, because it would prove
  nothing about the output. So the wrong files hold the mistakes that compile and then fail when they run, or
  print something else. The habits the compiler refuses (`.size`, `val`, `implements`, `s.split(",")`…) are quoted
  in `prompt.md` with the code and message their writer measured, and `verify` does not check those.
- **The outputs are proven; the messages are not.** `verify` compares outputs. The codes and messages in the `Not:`
  lines were measured with `frog run --vm` when the example was written, and nothing checks them again.
- **The engine is the C# one**, in the grader's sandbox. The compiler written in Froglet accepts some forms this one
  refuses (`Tools/Ccmel/DECISIONS.md`, D12): a `Not:` line may not hold there. Two examples, added on 2026-12-19,
  show such forms, which the reference grader (the one written in Froglet, R8) accepts: `text-repeat-method`
  (`"ab" * 3`, `repeat`, `padStart`, `padEnd`) and `loop-bare-condition` (a condition without parentheses). The C#
  `verify` fails them; the harness written in Froglet verifies them with a native frog:
  `Tools/FrogletEvals/flet/frog-evals verify --suite Tools/FrogletEvals/suites/froglet-usage --tasks
  text-repeat-method,loop-bare-condition --frog <native frog>`.
- **Eight examples depend on real time**, with margins of two to four times: `async-future-all`, `async-timeout`,
  `async-sleep`, `std-streams-map-async`, `std-streams-debounce`, `std-streams-throttle`, `std-streams-merge`,
  `std-actors-status`. They passed five runs in a row on a loaded machine.
- `std-platform-name` shows what Linux prints.

## Areas

| Prefix | Examples | About |
|---|---:|---|
| `text-` | 56 | building, searching, cutting, replacing, comparing and sorting Strings; text to number and back |
| `num-` | 29 | Int and Float arithmetic, division and remainder, rounding, overflow, ranges of values |
| `print-` | 15 | what `print` shows for each kind of value |
| `list-` | 39 | creating, changing, slicing, sorting, searching, copying, filtering and folding lists |
| `map-` | 23 | reading with a missing key, counting, iterating, grouping, merging, nesting |
| `set-` | 9 | sets, deques, sorted sets and maps, a priority queue |
| `loop-` | 18 | ranges, indexes, early exit, nested loops, two lists together |
| `null-` | 13 | values that may be absent: declaring, testing, defaults, chains |
| `class-` | 22 | fields, `init`, named constructors, inheritance, static members, text form |
| `iface-` | 8 | declaring, implementing, extending, using as a type |
| `record-` | 10 | declaring, copying with a change, equality, records as keys |
| `enum-` | 13 | plain enums, payloads, `match` |
| `generic-` | 8 | generic functions, records and enums |
| `fn-` | 19 | parameters, function types, lambdas, closures |
| `error-` | 16 | `Result`, `?`, try, catch and throw, custom errors |
| `module-` | 4 | imports and includes, as far as one sandboxed file can show them |
| `std-` | 71 | `std.math` 16, `std.streams` 12, `std.parallel` 11, `std.actors` 10, `std.sync` 9, `std.workers` 5, `std.platform` 3, `std.store` 3, `std.memory` 2 |
| `async-` | 15 | async functions, `await`, `Future.all` and `Future.any`, `pool`, timeouts |
| `recipe-` | 14 | whole small programs: word frequency, a state machine, a matrix, an aligned report… |

Only the nine packages the grader's sandbox can import have examples. `std.json`, `std.fs`, `std.http` and the
others are refused there (FLET1725), so nothing could prove an example of them.

When something a programmer expects does not exist (`split`, `map.keys`, a String index), the example keeps the
question and shows how it is done today.
