# Retiring the C# implementation

Plan, 18 December 2026, at `integrate/ai-first-selfhost` `ec11b88c`. Asked by the author the same day: remove the
C# completely, making sure everything is carried over first. A plan, not a decision: section 5 lists what only the
author decides.

## 1. The rule

Nothing C# is deleted while a row of the ledger (section 3) that it holds is open. A row closes when the
Froglet-written replacement passes a check that the C# also passes, with the same result, at the same commit.
Deleting tracked files needs the author's yes for each step and a dated line in `SPEC.md` (CONVENTIONS). Before the
first deletion, the tag `csharp-final` marks the last commit with the C#, so anything can still be read with
`git show csharp-final:<path>`.

## 2. What there is

36 C# projects, 1,274 files, 409,882 lines, 4,060 test methods. The Froglet-written side: about 129,000 lines
(`Tools/FletSelfHost` 74,113, `FletVm` 24,962, `FrogCliSelfHost` 14,796, `FletJvm` 6,917, `FletLlvm` 4,180, others).

| C# | Lines | Tests | Froglet-written today | Open |
|---|---:|---:|---|---|
| `Froglet` (compiler, VM, runtime, std) | 160,790 | 2,892 in `Froglet.Tests` (104,543 lines) | `FletSelfHost`, `FletVm`, `FletLlvm`, `FletJvm`; 502 of 502 programs print the same lines (checkpoint 2) | Flint (lot running); the .NET IL backend; hosting in .NET programs (`Hosting`, `Interop`); tiering; the 2,892 tests' cases not run on the native frog |
| `Tools/FrogCli` | 17,362 | (in `Froglet.Tests`) | `FrogCliSelfHost` | Command-by-command parity not listed |
| `Froglet.Packages` | 23,048 | | `frog install`, `build --package` | The diagnostic code registry (`FrogDiagnosticCodes.cs`): no new FLET code can be added without C# today |
| `Froglet.Packages.Native` | 7,003 | | partly (native packages) | To list |
| `Tools/FrogletLanguageServer` | 13,896 | 316 | none | All: editors get colors, errors, completion from it |
| `Froglet.DebugAdapter` | 1,479 | | none | All |
| `Tools/FrogletMcp` | 3,991 | 185 | `frog mcp` (one file) | Parity not listed |
| `Froglet.Js` (web target) | 5,534 | 148 | web target in `FrogCliSelfHost` (`PageRuntime.flet`) | Parity not listed; the JS interop spike |
| `Froglet.Workbench`, `Editors/Ribbit.Fgram` | 3,890 | 69 | `Compilation/ModuleGrammar.flet` only | `.fgram` reader, lowerer, editor services |
| `Froglet.Fory` | 4,143 | | 17 Froglet files use it | To list |
| `Froglet.Registry` (package registry server) | 9,670 | 286 | none | All |
| `Froglet.CodeRun` (runs the docs' examples) | 1,664 | 64 | none | All |
| `Froglet.Gpu` | 2,861 | 100 | none | All |
| `Web/Froglet.Playground.Wasm` | 1,196 | | none | The browser playground runs the C# compiler |
| `Froglet.Generators`, `Froglet.InterfaceModel` | 3,948 | | not needed without .NET hosts | Goes with decision 2 |
| `Tools/FrogletBenchmarks` (C# part) | 8,101 | | 1,670 lines of Froglet benches | Compares with .NET |
| `Tools/FrogletEvals` harness and grader (`feat/evals`) | 2,767 | | none | The grader is the C# engine: it refuses `repeat` and bare conditions |
| Small: `Froglet.Moss`, `FrogletNativeCoverage`, `FrogletLanguageStudio`, `FrogletCli`, `Examples/FrogletJsDemo`, `Docs/benchmarks/canon/dotnet`, `PackageSmoke` | about 1,300 | | | Port or drop, one line each in the ledger |

Outside this repository: FrogEngine's C# engine (`Core`, `Studio/FrogStudio.Kernel`) builds against its own copy of
`Froglet.csproj` for scripting. Retiring the C# here does not touch that copy.

## 3. The ledger: how "everything is carried over" is proven

`Docs/design/csharp-ledger.tsv`, one row per thing the C# does: each project, each `frog` command and option, each
LSP and MCP request, each test file, each diagnostic code. Columns: what, C# path, replacement, check, state
(open, covered, dropped by the author). `scripts/csharp_ledger.sh` prints the counts per project and lists the open
rows; a project may be deleted only when it prints 0 open.

The tests are the largest store of knowledge: 2,892 methods in `Froglet.Tests` alone. Most hold a Froglet source
and an expected result (output, diagnostics, a value). They are extracted once into data files, a source and an
expected file per case, run by a Froglet-written runner on the native frog and, while it exists, on the C# frog. A
case the extractor cannot read (a test of a C# API) gets its own row: ported by hand or dropped with the reason.

## 4. Lots, in order

Each lot runs on its own branch, under the usual rules (no C# edits until the deletion steps, tests and example,
handover), and closes rows of the ledger.

1. **Ledger and data.** The ledger and its script; the diagnostic code registry moved to a data file that the
   Froglet-written compiler reads (unblocks new codes); a grader for the evals on the native frog. No deletion.
2. **The tests as data.** Extract the cases of `Froglet.Tests`, then of the other test projects, run them on both
   frogs, list every difference. The longest lot; it shows what the native frog still lacks.
3. **CLI, MCP, CodeRun.** Every command and option of the C# frog checked on the Froglet-written one.
4. **Language parts.** Flint (running now), the workbench (`.fgram`), Fory, the web target and its tests.
5. **Editors.** The language server and the debug adapter written in Froglet, checked by the 316 LSP tests turned
   into request/response files.
6. **The rest.** The registry server, the playground in the browser, GPU, benchmarks: each as decided in section 5.
7. **No .NET anywhere.** Build the frog from a fresh clone without `dotnet` (decision 4), switch `scripts/check.sh`,
   the CI and the docs, then delete project by project in reverse dependency order: tests, tools, `Froglet.Js` and
   the others, `Froglet.Packages`, and `Froglet` last. One commit per project, each with the author's yes.

## 5. Decisions for the author

1. **.NET as a target.** Keep compiling Froglet to .NET (it needs the IL backend rewritten in Froglet), or drop it.
2. **Froglet inside .NET programs** (`Hosting`, `Generators`): drop it, or keep it for as long as FrogEngine's C#
   lives.
3. **The registry server, GPU, the browser playground:** rewrite each in Froglet, or drop it.
4. **Bootstrap:** how a fresh clone gets its first frog without .NET: a released frog binary downloaded by a
   script, or the compiler's generated C committed and built with clang.
5. **Order:** whether the editors (lot 5) come before the tests (lot 2): they are the part a user feels first.
