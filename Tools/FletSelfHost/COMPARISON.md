# The Froglet compiler written in Froglet, compared with the C# one

Tools/FletSelfHost ports the C# compiler of Froglet (Froglet/) to Froglet. It keeps the C# structure: one file per C#
file where Froglet allows it, the same algorithms, the same diagnostics and the same output. This file records how far
the port has gone, how close it is to the C# compiler, and how they compare in size and speed. GAPS.md lists what
Froglet could not express.

## Status

| Stage | C# | Ported | Parity |
|---|---|---|---|
| Text and diagnostics | Froglet/Text, Froglet/Diagnostics (Diagnostic, DiagnosticBag) | yes | through the lexer and parser dumps |
| Lexer | Froglet/Lexing | yes | identical tokens and diagnostics on every corpus below |
| Parser and syntax tree | Froglet/Parsing, Froglet/Syntax, Extensions/FletActiveSyntaxSet, FletPackageModel, FletPackageLimits | yes | identical trees and diagnostics on every corpus below |
| Bytecode compiler | Froglet/Compilation (BytecodeCompiler*, SourceModuleGraph, FletExternGlueSynthesis, AsyncLowerer, Semantics), Froglet/Bytecode, the parts of Hosting, ProjectSystem and Runtime it calls | yes | identical modules and diagnostics on every file it compiles; a module it emits runs as the C# one does (§Parity) |
| A native `frog` | Froglet/Cli's check and build | the front end only: `frog run --native main.flet` builds the lexer and parser with gcc (233 s on the PC, cached after) | lex: identical to C# on 5 files; parse: identical to the port on the VM on 6 files, Parser.flet included (2026-12-06, fix/selfhost-native) |

**Next stage, after the bytecode compiler runs end to end with parity:** a `frog` that Froglet's native backend builds
(Froglet → C → gcc), and that checks and compiles without .NET. It needs:

- the whole pipeline in Froglet: the front end and the bytecode compiler above, plus the command line's check and build;
- the native backend accepting every construct the port uses (each refusal, such as FLETC1511, goes into GAPS.md);
- the standard library pieces the port calls (files, paths, environment, process exit) available in the C runtime;
- its check and build times measured against the C# `frog` on the same corpus (§Speed).

A virtual machine without .NET (the bytecode interpreter itself in Froglet or C) is a possible later step. It is not
decided.

Not ported from the front end: FletAnalyzerDiagnostic, FletProviderDiagnostic and FletProviderDiagnosticMapper (the
analyzer and module-provider plumbing), FletActiveSyntaxSet.Create (it needs the package reader, which comes with the
bytecode stage), and FletPackageNames. The parser's extension paths (`use`-activated syntax) are ported, but nothing
exercises them yet, because every corpus parses with no active extension.

## Parity

Both compilers print a canonical dump of each input. The C# side is Tests/Froglet.Tests/SelfHost/FletSelfHostDump.cs,
and the Froglet side is Dump/DumpWriter.flet and Dump/TreeDump.flet. Two dumps are equal exactly when the compilers
agree.

- **Lex dump:** one line per token (kind, position, length, text, value), with interpolation parts nested under their
  token. Then the diagnostics: code, span, line:column and message.
- **Parse dump:** the tree, one line per node (class, kind, span) and one line per public property, in the order C#
  reflection gives them. Then the diagnostics.

| Corpus | Files | Lex | Parse |
|---|---|---|---|
| Every .flet file of the repository (examples, corpus programs, the port itself) | 423 | 423 identical | 423 identical |
| Every string literal of Tests/Froglet.Tests outside SelfHost, as a source file (regular, verbatim and raw literals; 8 characters or more; deduplicated) | 6,792 | 6,792 identical | 6,792 identical |
| Edge cases for the lexer, plus one file per line of them | 30 | 30 identical | 30 identical |
| FletSelfHostParityTests.MalformedSources: an input per error path of the lexer and the parser | 48 | 48 identical | 48 identical |

No divergence was left unexplained, because there was none at the end. The divergences found during the port were
mistakes in the port, fixed in the port.

`FletSelfHostParityTests` (xUnit) keeps the repository corpus, the malformed inputs, the test literals and a check of
the Unicode tables (§7 of GAPS.md) in the test suite. It compiles a call of Driver.flet's `runList` and runs it in the
test process on the virtual machine. A failure names the first differing line and column of each file that differs,
with the text around that column on both sides.

The test literals are extracted when the test runs (FletSelfHostTestLiterals.cs, which skips Tests/Froglet.Tests/SelfHost
itself), so a literal a new test adds is compared at the next run. They run in four shards, under their own trait:

```
dotnet test Tests/Froglet.Tests --filter "Category=SelfHostLiterals"
dotnet test Tests/Froglet.Tests --filter "FullyQualifiedName~SelfHost&Category!=SelfHostLiterals"
```

The first runs only the literals; the second runs every other self-host test.

One thing is compared through UTF-8 rather than exactly: a lone surrogate in a dump. The lexer cuts a character
outside the BMP (a 🐸 in ten of the test literals) into two one-unit BadTokens, whose texts are the two halves. The port
reads a String's code units through UTF-8 (GAPS.md §1), where a lone surrogate is U+FFFD, so its dump cannot hold one.
The test therefore compares the C# dump as it reads back from a UTF-8 file. The tokens' kinds, positions and lengths
are compared as they are.

### The bytecode compiler

Both compilers compile each file the way `FletCompilation` compiles a file with no project manifest, on the
compilation platform's pass, against the host of `frog run` (FletSelfHostBytecodeTests.cs's header lists what that
covers). Both print a canonical dump of the result: Tests/Froglet.Tests/SelfHost/FletSelfHostModuleDump.cs on the C#
side, Dump/ModuleDump.flet on the Froglet side. The dump holds every function, with its instructions, constants,
parameters, captures and debug information, then the classes, enums, records, exports, event handlers, and the
diagnostics. FletSelfHostModuleDump also reads a dump back into a BytecodeModule. A program the port compiled is then
run on the C# virtual machine from its dump, and must print what the C# compiler's module prints and fail the same
way.

The 2026-12-13 Windows run of FletSelfHostBytecodeTests compared **11,778 test literals** across four shards.
All dumps matched and none were skipped. All 122 execution programs matched, including the four copy-control
programs. The standalone comparison stops before the analyzer pass.
It checks malformed @allow directives and preserves core diagnostics without reporting unused suppressions.

The final repository run on the same day compared 2,981 inputs. All outputs matched, with no skips.
This includes the 15 platform cases, three standard library cases and 20 component imports that
the preceding run skipped. The comparison covers bytecode and diagnostics. Additional tests compare
three executed import-precedence examples and nine cases covering markup, variant contracts, state
diagnostics, encoded addresses, SVG, entities and a form with more than 32 dynamic values.

The original baseline below predates the platform selection, library sources and synthesis changes.

| Corpus | Files | Identical | Different | Skipped by the port | Runs that differ |
|---|---:|---:|---:|---:|---:|
| Tests/Froglet.Corpus/programs, compiled and run | 95 | 93 | 0 | 2 | 0 of 93 |
| Every .flet file of the repository, compiled | 423 | 262 | 0 | 161 | — |
| The test literals, compiled | 6,792 | 6,605 | 0 | 187 | — |

The original baseline skipped files when a C# callback was missing. The three corpora had the following gaps.

- FLETSH04, 236 files: a module provider the host registers, which runs C# code;
- FLETSH02, 78 files: platform constructs (`@platform`, `when platform`), whose selection is not ported;
- FLETSH01, 20 files: extension lowering (`use`-activated syntax);
- FLETSH03, 16 files: source the compiler writes for json.decode, std.dom or std.trace.

A skipped file is not compared: the port stops before its bytecode compiler runs, and the tests count the file. As
with the lexer and the parser, every divergence found during the port was a mistake in the port, fixed in the port.

`FletSelfHostBytecodeTests` keeps all three in the test suite (the literals under the SelfHostLiterals trait), with a
round trip of every module dump. It compiles a call of CompileDriver.flet's `runCompileList` once per test process.
The whole SelfHost suite, literals included, takes about six and a half minutes on the PC of §Speed.

## Porting rule

The port follows the C# compiler; the C# compiler does not wait for the port.

- **A branch that changes a part already ported** (Froglet/Lexing, Froglet/Parsing, Froglet/Syntax, Froglet/Text,
  Froglet/Diagnostics, Froglet/Extensions' ported files, and the bytecode compiler once it lands) ports the change into
  Tools/FletSelfHost on the same branch. It also adds a .flet file, or a MalformedSources entry, that exercises the
  change, so that the parity tests compare it.
- **A branch that changes a part not yet ported** (the rest of Froglet/Compilation, Froglet/Bytecode, the virtual
  machine, the extern and FFI glue, the manifest, capabilities) tells the self-host session when it starts what it
  changes. The change goes into §Port backlog, and is ported once it lands on main.
- **The port takes changes from main only,** never from a branch still in flight. An in-flight change stays a note in
  the backlog until it lands.

## Port backlog

The port matches main at **f33f3455** (5 December 2026): the lexer and the parser on main, and the bytecode compiler on
feat/selfhost, which merged f33f3455.

Since 2026-12-22 the port reads what a project compiles against: `project.pad` in both formats
(ProjectSystem/FletManifestSyntax.flet and FletProjectManifestLoader.flet, whose headers say which settings are left
out), `frog.lock` (FletDependencyLock.flet), package names (FletPackageNaming.flet) and
FletInstalledPackageSet.Load (FletInstalledPackages.flet; FLET1730 to FLET1734, FLET1737, FLET1738, FLET1747 and
FLET1748). The device capabilities the whole program must ask for (FletCapabilityChecks.CheckUses, FLET4202) are
checkRequested in SourceModuleGraph.flet, and the run-time grants (FletRuntimeGrants.FromManifest, FLET3006)
Tools/FrogCliSelfHost/src/Cli/RuntimeGrants.flet and the native runtime. The rows below that say the port reads no
manifest or lock, or that the run-time grants are not ported, were written before.

Changes on main since then, in a part ported or to be ported:

| Commit | Change | Ported |
|---|---|---|
| 4e4cc2d3 | Language workbench: FletSourceMap (new); SourceModuleGraph compiles a provider's Froglet source as a module of its own; FletCompilation moves its diagnostics back into the user's file | no: the port refuses module providers (FLETSH04, GAPS.md) |
| b9c6c498 | feat/froglet-tracy merged: std.trace's plot and frame natives (StandardTraceModule); the C backend's Tracy instrumentation (CFunctionEmitter, FletCCompiler, FletCDom, froglet-tracy.h) | nothing to port: the port reads native functions from the host's surface, and the C backend is not part of it |
| 69b83b22 | feat/caps-forbid merged: the manifest's `forbid` lines (FletProjectForbids, FletProjectForbidsReader, FletProjectManifest.Forbids); SourceModuleGraph.CheckForbidden (FLET1739); FletInstalledPackageSet.Load refuses a forbidden package (FLET1747) | yes: FletProjectForbids's lookups and FletProjectManifest.forbids (ProjectSystem/FletProjectManifest.flet), checkForbidden and its helpers (SourceModuleGraph.flet). Not exercised by the parity tests: neither side reads a manifest there, and the port has no manifest reader. Not ported: the reader, the installer's side, FLET1747 (FletInstalledPackageSet.Load is not ported) |

Ported on the branch that makes the change (the porting rule below), so already in the port when the branch lands:

| Branch | Change | Ported |
|---|---|---|
| feat/for-optional-source | `for (item in x?)`, an optional iteration source (spec ?9.2): over a nullable `x` the loop runs when it is not null and zero times when it is; the operand's type decides between it and Result propagation; FLET1474 for an operand that is never null. Compiler: BytecodeCompiler.OptionalSources.cs (new), CompileForStatement, CompileLoweredIteration, FletNarrowingAnalysis's `for` case, AsyncLowerer.LowerFor, LoweredOptionalSourceExpressionSyntax (new). Test input: Tests/Froglet.Corpus/programs/for-optional-source.flet (96 corpus programs now) and the literals of OptionalForSourceTests.cs, which hold the async cases | yes: BytecodeCompiler.flet (the OptionalSources.cs section, compileForStatement, compileLoweredIteration and the lowered-expression dispatch), Semantics/FletNarrowingAnalysis.flet, AsyncLowerer.flet (lowerFor; lowerPropagation now returns the lowered node), Syntax/SyntaxNodes.flet. Identical bytecode to C# on the corpus program and on the test literals (?Parity) |

Announced by branches in flight, not on main yet:

| Branch | What it changes in a ported or to-be-ported part |
|---|---|
| fix/ffi-review | The parser's FLET1114, ported on that branch. Not yet ported: SourceText.AppendedAt; FLET1860 for user code naming `__ffi_*`; glue spans mapped in Emit and in SourceModuleGraph; GlueStart and OwnerSpan hardened; FLET1861 for a Float32 extern constant out of range; the C backend's FLETC1511 fallback; hosting (DLL version order on Windows, CRT aliases); FLET1114 in the code lists |
| feat/manifest-froglet-block | Three fixes to FletManifestSyntax, Lowering and Migration |
| perf/vm-il-memory | BytecodeCompiler gives CreateList's Operand2 an element-form hint from List&lt;T&gt; (changes the bytecode dump); BytecodeModule and FletClass cache metadata; the VM, IL, externs, std |
| fix/vm-int-compare | Ints compared as Ints in the VM (removes a workaround of §What was hard) |
| feat/owner-names | FletPackageNaming (new); SourceModuleGraph and FletInstalledPackages: owner.name imports, short-name file layout, lock aliases; FletDependencyLock aliases; FLET1513 and FLET1516 messages and spans |
| feat/private-deps | FletManifestLowering and Migration: a `registries { }` block, dependency blocks with `version`, `registry`, `path`; FletPackageMetadata(Builder): Registries, a dependency's Registry and Path; FletRegistryAddress (new); FletDependencyLock format 2 (registries, registry, path; a newer format asks to update frog); FletGitSource git+ssh; FletInstalledPackages path packages; FLET1516 to FLET1518 variants, FLET1524 wording, FLET1732 |
| fix/lang-workbench-review | SourceModuleGraph and FletModuleProviders: OwnerDirectory, a synthetic "language:&lt;folder&gt;" package, FLET1738 and FLET1736 variants; the Lexer's range constructor made public; FletSourceMap's lookups half-open |
| fix/il-nullable-if-join | BytecodeCompiler.IfExpressions: an if expression whose branch types differ (a class and null, Int and null) ends its else branch with a Jump to the join, so that the IL and C tiers convert on both edges; this fixes the IL and native refusal of the port (GAPS.md, Bugs found) and changes the bytecode dump: the port's `compileIfExpression` follows it |
| claude/frog-bind-96f1ad | FLET1861 for an exported extern constant is removed: such a constant is imported like a function (`import raw.{X}`, `raw.*`, `include raw`; FLET1308 on a name clash). BytecodeCompiler.ExternBlocks (DeclareExternConstant, LinkExternConstantImport), the import loop, SourceModuleGraph's exported names. The port reports FLET1861 today (BytecodeCompiler.flet) and follows it |
| feat/caps-grants, feat/caps-fletmod | Runtime grants (FLET3006), std.fs and std.env, the .fletbc file and its verifier (FLET6001 to FLET6004), the C backend's HostCalls. Not ported parts; caps-forbid, their first part, landed (above) |
| feat/std-packages | Phase 1 (e096ed35): Froglet/ProjectSystem/Bundled, a catalog of the packages shipped with Froglet; no compiler change. Phase 2: http, fory and codec become std.http, std.fory and std.codec, the old names silent aliases (FletHost.CanonicalModuleName, ModuleAliases); SourceModuleGraph normalizes `exclude`, FLET1736 names the module as written. The port follows in FletHost (its surface needs the aliases), SourceModuleGraph and the bytecode compiler's `excludedAutoIncludes` check |
| feat/tool-commands | The manifest's `commands`, `sandbox` and `tools` blocks (FLET1527 to FLET1529), std.cli (FLET3007), FLET3006's messages, frog.lock's tools. Nothing to port: the port does not read manifests, and std.cli reaches it through the host's surface |
| feat/private-deps | The manifest's `registries` block and `registry`/`path` dependencies, frog.lock format 2, git+ssh, path packages in FletInstalledPackages, FLET1516 to FLET1518, FLET1524 and FLET1732 messages. Nothing to port: the port reads no manifest or lock, and its FletInstalledPackages keeps only the lookups the compiler makes |

## Size

Lines per file, comments and blank lines included, C# against Froglet. The port mostly keeps one file per C# file.
Where Froglet forced a merge (GAPS.md §13), the C# lines are summed.

| C# | Lines | Froglet | Lines | Ratio |
|---|---:|---|---:|---:|
| Text/TextSpan.cs | 14 | Text/TextSpan.flet | 23 | 1.64 |
| Text/TextPosition.cs | 3 | Text/TextPosition.flet | 11 | 3.67 |
| Text/SourceText.cs | 136 | Text/SourceText.flet | 168 | 1.24 |
| Diagnostics/Diagnostic.cs | 33 | Diagnostics/Diagnostic.flet | 48 | 1.45 |
| Diagnostics/DiagnosticBag.cs | 28 | Diagnostics/DiagnosticBag.flet | 31 | 1.11 |
| Lexing/Lexer.cs | 553 | Lexing/Lexer.flet | 535 | 0.97 |
| Lexing/UnitLiteralTokenValue.cs | 19 | Lexing/UnitLiteralTokenValue.flet | 13 | 0.68 |
| Lexing/InterpolatedStringTokenValue.cs | 16 | Lexing/InterpolatedStringTokenValue.flet | 36 | 2.25 |
| Syntax/SyntaxKind.cs | 192 | Syntax/SyntaxKind.flet | 184 | 0.96 |
| Syntax/SyntaxFacts.cs | 78 | Syntax/SyntaxFacts.flet | 92 | 1.18 |
| Syntax/SyntaxToken.cs | 24 | Syntax/SyntaxToken.flet | 21 | 0.88 |
| Syntax/SyntaxTree.cs | 47 | Syntax/SyntaxTree.flet | 43 | 0.91 |
| Syntax/*.cs, the 20 node files (SyntaxNodes.cs 1,271, AsyncLoweredSyntax.cs 182, ExtensionSyntaxNodes.cs 120, ExternBlockSyntax.cs 112, …) | 2,401 | Syntax/SyntaxNodes.flet | 2,909 | 1.21 |
| Parsing/Parser.cs and its 14 partial files | 3,442 | Parsing/Parser.flet | 3,286 | 0.95 |
| Extensions/FletActiveSyntaxSet.cs | 223 | Extensions/FletActiveSyntaxSet.flet (without Create) | 149 | — |
| Extensions/FletPackageModel.cs | 196 | Extensions/FletPackageModel.flet | 362 | 1.85 |
| Extensions/FletPackageLimits.cs | 276 | Extensions/FletPackageLimits.flet (without FletPackageNames) | 93 | — |
| **Ported files, comparable rows** | **7,182** | | **7,762** | **1.08** |

Code that exists only because Froglet lacks a library function, with no C# file to compare:

| Froglet | Lines | Stands in for |
|---|---:|---|
| Host/Chars.flet | 167 | `string[i]`, char.IsLetter / IsDigit, Encoding.UTF8 |
| Host/UnicodeTables.flet | 77 | System.Char's Unicode data (generated) |
| Host/Files.flet | 85 | File.ReadAllText / WriteAllText, Environment |
| Host/Numbers.flet | 64 | long.TryParse, double.TryParse |
| Host/StringBuilder.flet | 58 | StringBuilder, string.Join |
| Runtime/FletTypeFacts.flet | 109 | the part of Runtime/FletTypeFacts.cs the parser calls |
| Dump/*.flet, Driver.flet, main.flet | 277 | the test harness (FletSelfHostDump.cs on the C# side) |

The Froglet files are about as long as the C# ones. Three things make them longer:

- Every `if` body takes braces.
- Records with members become classes with constructors (GAPS.md §4).
- Every node lists its properties by hand (§20).

Two things make them shorter:

- Braces open on the same line rather than on their own.
- There are no `using` lines, though import lines replace some of them.

The bytecode compiler, against the C# files at f33f3455:

| C# | Lines | Froglet | Lines | Ratio |
|---|---:|---|---:|---:|
| Compilation/BytecodeCompiler.cs and its 31 partial files | 18,906 | Compilation/BytecodeCompiler.flet | 20,811 | 1.10 |
| Compilation/SourceModuleGraph.cs | 1,499 | Compilation/SourceModuleGraph.flet | 1,626 | 1.08 |
| Compilation/AsyncLowerer.cs | 1,530 | Compilation/AsyncLowerer.flet | 1,897 | 1.24 |
| Compilation/FletExternGlueSynthesis.cs | 399 | Compilation/FletExternGlueSynthesis.flet | 666 | 1.67 |
| Compilation/Semantics: ControlFlowAnalyzer, FletNarrowingAnalysis, GenericTypeNames, TypeAnalysisFacts | 1,270 | Compilation/Semantics, the same four | 1,613 | 1.27 |
| Bytecode/*.cs, 14 files | 1,112 | Bytecode/*.flet, 7 files | 933 | 0.84 |
| Runtime/FletTypeFacts*.cs | 1,158 | Runtime/FletTypeFacts.flet | 1,087 | 0.94 |
| **Ported files, comparable rows** | **25,874** | | **28,633** | **1.11** |

FletExternGlueSynthesis is the longest relative to C#: C# builds the glue with one chain of `.Append` calls, which the
port splits into one statement per piece (GAPS.md, Bugs found: checking a chain takes exponential time).

Partly ported, so not compared line for line: Hosting (FletHost, FletConstantModule, FletFeatureRegistry,
FletModuleProviders: 875 lines), ProjectSystem (FletCapabilities, FletEdition, FletInstalledPackages,
FletProjectManifest, FletProjectSettings: 346 lines), and Runtime/FletValue and FletNumericType (212 lines). The port
keeps of them what the compiler calls. FletHost.flet also reads the host's surface, which has no C# counterpart.
FletSourceSynthesisDetection.flet (197 lines) decides when C# would synthesize source, for FLETSH03. The test harness
adds Dump/ModuleDump.flet (309 lines), CompileDriver.flet and Bench.flet.

## Speed

`Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh` (one command, Git Bash or Linux) times both compilers phase by
phase on the same files: the C# compiler in process (`FrogletBenchmarks selfhost-phases`), the port under `frog run`,
timing itself with `now()` (Bench.flet). Each side reads its inputs once, then runs one warm-up round and 3 timed
rounds over all of them; the table gives the median of the timed rounds, their range, and how many times the C# median
it is. The compile phase takes the files the port compiles whole (a FLETSH diagnostic leaves a file out, on both
sides). By default a run stays under 5 minutes, builds included: a fixed sample of each corpus, drawn with seed 1 (40
of the 423 repository files, 300 of the 6,792 test literals), the VM tier only, and a hard limit of 300 seconds after
which it summarizes what it has, marked partial. `--full` takes the whole corpora, 2 + 5 rounds and every tier, and is
long (about an hour on this PC): it is run only when asked.

Run on 6 December 2026, 02:15: AMD Ryzen 7 5700X3D (8 cores, 16 threads), 32 GB, Windows 11 (10.0.26300), .NET
10.0.2, frog published Release from the same tree. Commit b81a0a97 with the harness changes of the commit that adds
this section (Bench.flet, the script; the port's compiler itself unchanged). The machine was shared: CPU 91 % busy at
the start, 61 % at the end (other sessions' test runs), so both sides ran under the same load, and the ratios are
steadier than the times. The whole run took 118 seconds.

| Corpus | Phase | Files | C# in process | Froglet, VM | Froglet, IL | Froglet, native |
|---|---|---:|---:|---:|---:|---:|
| repository sample | lex | 40 | 12 ms (11–14 ms) | 1.05 s (0.84–1.12 s), ×91 | refused | refused |
| repository sample | lex + parse | 40 | 25 ms (24–26 ms) | 1.17 s (1.04–1.18 s), ×48 | refused | refused |
| repository sample | compile | 25 | 18 ms (18–19 ms) | 432 ms (407–449 ms), ×24 | refused | refused |
| literal sample | lex | 300 | 3 ms (3–3 ms) | 103 ms (94–276 ms), ×38 | refused | refused |
| literal sample | lex + parse | 300 | 6 ms (6–7 ms) | 281 ms (281–323 ms), ×46 | refused | refused |
| literal sample | compile | 294 | 66 ms (63–77 ms) | 1.21 s (1.16–1.21 s), ×18 | refused | refused |

- **What a user of the port feels first is not in the table:** before its first round, each `frog run --vm` of the
  port spends 34 s (median of its 2 processes) outside the timed rounds. That is the C# compiler compiling the port's
  28,600 lines to bytecode, the VM's start, reading the inputs, and the compile phase's choice of files. The C# side
  spends 0.3 s a process. Each `frog run` of the port paid it again: both processes compiled the port anew.
- **IL and native refused the port** in that run (GAPS.md, Bugs found): `T? t = if (c) next() else null;` stopped the
  IL tier with FLETIL1305 and so the native tier with FLETC1503. fix/il-nullable-if-join fixes it (below).

### The IL tier, with fix/il-nullable-if-join

Run on 6 December 2026, 02:58, on the same PC, sample and rounds, with a frog published from fix/il-nullable-if-join
at 0e3d15f3 (not on main yet; it ends an `if` expression's else branch with a jump to the join, which the IL tier
needs) and the port at 9aede572 with this section's harness change (one process a tier for both corpora). CPU 100 %
busy at the start, 87 % at the end; 287 seconds in all. The VM column is measured again in the same run.

| Corpus | Phase | Files | C# in process | Froglet, VM | Froglet, IL | Froglet, native |
|---|---|---:|---:|---:|---:|---:|
| repository sample | lex | 40 | 22 ms (16–25 ms) | 551 ms (549–598 ms), ×25 | 817 ms (815–880 ms), ×37 | refused |
| repository sample | lex + parse | 40 | 32 ms (31–33 ms) | 1.77 s (1.27–2.74 s), ×55 | 1.61 s (1.50–1.70 s), ×50 | refused |
| repository sample | compile | 25 | 24 ms (22–27 ms) | 498 ms (498–571 ms), ×21 | 588 ms (527–610 ms), ×24 | refused |
| literal sample | lex | 300 | 4 ms (4–4 ms) | 118 ms (110–125 ms), ×30 | 189 ms (188–191 ms), ×48 | refused |
| literal sample | lex + parse | 300 | 8 ms (8–9 ms) | 452 ms (403–481 ms), ×56 | 544 ms (433–837 ms), ×68 | refused |
| literal sample | compile | 294 | 75 ms (64–80 ms) | 1.41 s (1.41–1.59 s), ×19 | 1.73 s (1.58–1.96 s), ×23 | refused |

- **The IL tier compiles and runs the whole port.** It is not faster than the VM here: slower on five rows of six, by
  15 to 60 %. Why has not been profiled; the IL tier keeps a value dynamic where two paths join with different types,
  and the port has many such joins, but that is a lead, not a measurement.
- **Compiling the port** takes 158 s on the IL tier before the first round (40 s on the VM, 0.4 s for the C# side's
  start-up), on a machine at 87 to 100 % busy.
- **Native refuses the port** (FLETC1510): the C backend does not index a `List<UInt8>?` narrowed by a null test, in
  the port's own file reading (Host/Files.flet, readAllText). GAPS.md, Bugs found.
- The C# medians are about 1.5 to 2 times those of the first run: the machine was busier. Compare the ratios within
  one run.

- **Read with care:** these are the VM's interpreter against a JIT-compiled C# compiler. Why lexing is the furthest
  behind (×38 to ×91) and compiling the closest (×18 to ×24) has not been profiled.
- Not run: `--full`, and CT 211 (the agents VM was loaded when this was measured; the script is written for Linux too,
  where it reads the load average, and has not been run there yet).

## What was hard to express

- **Characters.** The lexer works on UTF-16 code units it decodes itself (GAPS.md §1). Every character comparison
  becomes an Int comparison, and each carries a comment naming the character.
- **No partial classes and no import cycles.** The parser's 15 files became one class, and the 19 node files became one
  file (§13).
- **Reflection.** The parse dump walks properties in reflection's order. 96 node classes list theirs by hand, checked
  against reflection over Froglet.dll (§20).
- **Typing empty collections and sibling branches.** `[]`, `{}` and `if` expressions over sibling node types needed
  typed locals (§22, §25).
- **Line breaks inside parameter lists** are an error, so every signature sits on one line (§21).
- **A bug in the Froglet VM.** Int `>` compares through `double`, so the 19-digit overflow check of `long.TryParse` had
  to compare digits.

The bytecode compiler added these:

- **One class of 20,811 lines.** BytecodeCompiler is 32 partial C# files. Froglet has no partial classes (§13), so the
  port was written one part per C# file, assembled into Compilation/BytecodeCompiler.flet (each C# file a section),
  which is checked as a whole. Each check takes about a minute.
- **The C# idioms the compiler leans on.** Its 18,906 lines use out parameters (§15), tuples (§18), generic methods
  (§43), local functions (§44), `?:` (§50), `is` bindings inside `&&` (§51) and maps keyed by object identity (§48).
  Each became a result class, a nested `if`, a copied function or a map keyed by an index. GAPS.md lists them one by
  one, with where they occur.
- **The host is C#.** The compiler asks its host for the signatures of native functions, types and events, and the
  host's modules are C# classes. The port does not reimplement them. It reads the C# host's tables from a text file
  (FletSelfHostHostSurface.cs writes it, Hosting/FletHost.flet reads it), so the native ids it emits are the C# ones.
- **Source generation.** The host supplies project-independent modules for its own target. The port generates
  the JSON, DOM, trace, future and handle helpers. The C# raw strings for those helpers use LF on every system,
  keeping bytecode source positions independent of checkout line endings. Providers that need a project, installed
  extensions and some platform-file operations still require the original host.
- **Three more bugs in the C# implementation** (GAPS.md, Bugs found):
  - a user type named like a built-in (LengthUnit) passes `frog check` and fails at run time with a message that
    names the same type twice;
  - `str` and interpolation cut a String at 16,370 characters, so the dumps concatenate instead;
  - checking a chain of calls takes exponential time, so the glue writer appends piece by piece.
