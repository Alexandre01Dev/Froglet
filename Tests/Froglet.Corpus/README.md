# Froglet program corpus

Self-contained Froglet programs used for differential testing: VM vs typed IL today, VM vs JS (Node) in
phase A18 of LILLYFRAME_PROMPT.md. Every program needs only the standard module (`std`, exposed globally),
prints its results with `print`, and needs no engine host, native module or `froglet.fletproj`.

## Layout

- `programs/` — the sources. A single-file program is `programs/<id>.flet`; a multi-file program (imports
  `include a.b`) is a folder `programs/<id>/` whose entry is `main.flet`.
- `expected/<id>.out` — the exact stdout recorded from the VM (`\n` line endings).
- `corpus.json` — the manifest.

## Manifest (`formatVersion` 1)

```json
{
  "formatVersion": 1,
  "programs": [
    {
      "id": "compilation-l477",
      "path": "programs/compilation-l477.flet",
      "entry": "script",
      "expected": "expected/compilation-l477.out",
      "expectedErrorCode": "FLET4000",
      "source": "Tests/Froglet.Tests/CompilationTests.cs:477",
      "il": "divergent:different-output, threw FletIlThrownException"
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `id` | Stable unique id (kebab-case). |
| `path` | Entry file, relative to this folder. |
| `entry` | `script` (one file) or `multi-file` (entry plus imported modules next to it). |
| `expected` | Path of the recorded stdout, or `"record"` for a program not recorded yet (the test fails until it is). |
| `expectedErrorCode` | Optional. The runtime error code the VM ends with (the program's uncaught `throw`, e.g. `FLET4000` or a class name); stdout before the error is still compared. |
| `source` | Where the program comes from (test file and line of the inline snippet, or example path). |
| `il` | Recorded typed-IL status: `match` (same stdout and same success/failure as the VM), `fallback:FLETILxxxx` (IL tier refuses the module) or `divergent:…` (compiles but behaves differently — a known IL gap). |

## Running and recording

`Tests/Froglet.Tests/CorpusTests.cs` runs every program on the VM against `expected`, and on the IL tier
against `il`:

```bash
dotnet test Tests/Froglet.Tests/Froglet.Tests.csproj --filter FullyQualifiedName~CorpusTests
# (re)record expected outputs, error codes and IL statuses into this folder:
FROGLET_CORPUS_RECORD=1 dotnet test Tests/Froglet.Tests/Froglet.Tests.csproj --filter FullyQualifiedName~CorpusTests
```

To add a program: drop it in `programs/`, add an entry with `"expected": "record"`, record, then review the
diff of `expected/` and `corpus.json` before committing. Never re-record to make a regression pass.

## Coverage of the 0.2 language features

The first 71 programs were extracted at phase A0, so they use nothing added since: no unit literals, no
function values, no enums, no `Result`, no records. Ten programs were added to close that gap, one per
delivered phase, because this corpus is also the acceptance suite for the native backend planned in
`LILLYFRAME_PROMPT.md` — a construct no program here exercises is a construct no backend is held to.

| Program | Feature | Recorded IL status |
|---|---|---|
| `units-arithmetic` | A6 unit literals, arithmetic, `.value`/`.unit` | `match` |
| `string-interpolation` | A1 interpolation, escape, nesting | `match` |
| `function-values` | A2 function values that capture nothing | `match` |
| `closures-capture` | A2 closures that capture, fresh cell per iteration | `match` |
| `named-arguments` | A3 defaults and named arguments | `match` |
| `if-expression` | A4 `if` as an expression, `??` | `match` |
| `child-blocks` | A5 trailing child block as `children` | `match` |
| `enums-match` | A7 enums, payload variants, exhaustive `match` | `match` |
| `result-propagation` | A7 `Result`, `Ok`/`Err`, `?` | `match` |
| `records-with` | A7 immutable records, copy-with, equality | `match` |
| `collections-stack-set-deque` | `Set`, `Deque`, `List.pop`/`last`, Map removal order | `match` |
| `collections-priority-queue` | `PriorityQueue` order, ties in push order | `match` |
| `collections-persistent` | `PersistentList`/`PersistentMap` in records, an undo history | `match` |
| `collections-sorted` | `SortedMap` floor, ceiling and range; `SortedSet` order | `match` |
| `collections-slot-map` | `SlotMap` handles, a stale handle, dense iteration | `match` |
| `example-ds-*` (7) | The worked examples of `Examples/Froglet/data_structures/`: List as a stack, Deque BFS, Map/Set, PriorityQueue Dijkstra, SortedMap floor/range, SlotMap stale handles, persistent history | `match` |
| `stdlib-conversions` | §13.1 `Int` truncation and `FLET2009`, `Float` of a `Number`, `String` | `match` |
| `stdlib-collections` | §13.2–13.4 `len`, `range`, `min`/`max` of two numbers and of collections, `clamp`, `typeOf` | `match` |
| `stdlib-assert-panic` | §13.5 lazy `assert` message, `panic` as `Never`, uncaught `FLET2010` | `match` |
| `stdlib-int-nan` | §13.1 an uncaught `Int(NaN)` ends the program with `FLET2009` | `match` |

Read as a measurement, that table is the distance between the language and a backend that consumes the
typed IR. **All ten are lowered**, and the corpus caught every transition on its own, which is what it is
for — none of them changed a recorded output:

- `closures-capture`, from `fallback:FLETIL1405` to `match`, when shared capture cells landed;
- `result-propagation`, from `fallback:FLETIL1401` to `match`, when data-carrying enums were lowered;
- `enums-match`, from `FLETIL1401` to `FLETIL1305` to `match`, the second step when the flow analysis learned
  to widen a merged stack slot.

A recorded status is not a claim that every program in the language lowers. It says that these programs do,
and that their output is the same on both backends. The remaining limits are recorded as fallback codes
wherever a program meets one, which is the honest form of the measurement.

## Origin

Extracted from inline snippets of `Tests/Froglet.Tests/*.cs` that print and run with only `std`, from
`Examples/Froglet/*.flet` (excluding host-dependent ones: `core/`, `events.flet`, `packages/`,
`il_*`, `interop/`, `project_startup/`, `generated_native_attributes.flet`, `errors/`) and from
`Editors/VSCode/test/fixtures`. `Examples/FrogWeb` is not executable and is excluded. Snippets that test
compile errors, need custom native modules (`tick`, `game.start`), feature manifests (LanguageModdingTests)
or a project manifest were left out.
