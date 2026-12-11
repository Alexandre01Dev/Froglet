# CCMEL: design decisions

CCMEL is the Froglet compiler written in Froglet. Each entry says what was decided, the options weighed, and why. The
simplest option that keeps the goal (a compiler that compiles itself to a fixed point) won each time.

## D1. CCMEL builds on Tools/FletSelfHost instead of starting over

Tools/FletSelfHost already ports the C# front end and bytecode compiler to Froglet, with parity tests against C# on
hundreds of files and thousands of literals. Rewriting a compiler would have produced a second, weaker one. CCMEL is
FletSelfHost plus what a self-hosting compiler needs and the port lacked: a bytecode file writer, file access that a
bytecode file may carry, and an entry point.

## D2. The output is the .fletbc bytecode file, the one FletVm reads

The goal names "the target of the dev VM": FletVm (Tools/FletVm, the VM written in Froglet) reads `.fletbc`
(FROGLET_SPEC.md §15.9). CCMEL's writer (src/Ccmel/BytecodeWriter.flet) ports FletBytecodeWriter.cs byte for byte, with
the C# writer's default options (sources and debug information kept, paths as given). Native code (Froglet's C
backend) was not chosen: it needs a C toolchain at every stage and CCMEL's front end has no C emitter.

## D3. File access through std.fs and std.env, not extern "c"

FletSelfHost reads files with `extern "c"` (fopen, fread). A `.fletbc` file cannot carry an extern (FLET6004: it binds
a native library of the machine it was compiled on), and FletVm refuses CallExtern. So CCMEL reads and writes through
the standard modules std.fs and std.env, which a bytecode file names like any native function.

- std.fs had text only. It gained `readBytes` and `writeBytes` (Froglet/StandardLibrary/Files/StandardFsModule.cs),
  the smallest fix FletSelfHost's GAPS.md §2 names. That is the only change to the C# compiler side, and it is an
  addition to the standard library, not to the compiler.
- FletVm gained the same functions (Tools/FletVm/StandardLibrary/GrantedFilesModule.flet), implemented with its own
  externs. They exist only when the runner grants a folder (FLETVM_FS) and a variable prefix (FLETVM_ENV): a mod run
  by FletVm still gets neither.
- Arguments come from CCMEL_* environment variables: Froglet gives a program no command-line arguments on every tier.

The Froglet Canon packages (canon.fs, canon.process) offer the same, with Result types. CCMEL can move to them once
they are on main; nothing in CCMEL's design depends on which file API it calls (src/Host/Files.flet is the one seam).

## D4. Decimal-to-double parsing in Froglet, exact

FletSelfHost parses float literals with strtod (an extern). CCMEL parses them itself (src/Host/Numbers.flet): the
exact fast path when the digits fit 2^53 and the power of ten is exact, otherwise the exact quotient of two big
integers, rounded half to even. That is what .NET's parser returns, so the module is the same.

## D5. An overlay, not a copy

CCMEL's own files are few (src/). bootstrap.sh assembles the compiler in Tools/Ccmel/build/src: every .flet file of
Tools/FletSelfHost, then src/ over it (replacing Host/Files.flet, Host/FileSystem.flet, Host/Numbers.flet and
main.flet). The port stays one source of truth, its parity tests keep running unchanged, and the native build of the
port (which needs the C runtime's externs) keeps working.

## D6. Two refusals of the port were lifted, in the port

- FLETSH04: the port refused every import when the host registers generated module providers (std.math, std.actors,
  ...), because the surface gave only their count. The surface now lists their names, and only those modules are
  refused; any other import is a file, as in C#.
- FLETSH02: the port refused any file whose text contains "abstract", or "when" and "platform" (C#'s cheap pre-test).
  It now looks at the parsed tree, as FletPlatformFile.Analyze does: a file without a real construct (a @platform
  annotation, a module-level abstract function, a `when platform`) is selected as it is.

Both changes make the parity tests compare more files than before.

## D7. The host surface is committed

CCMEL compiles against the host of `frog run` (its native functions, types and modules), which only C# can describe.
Tools/Ccmel/host-surface.txt is written by `CcmelHostSurfaceTests` (CCMEL_WRITE_SURFACE=1) and checked by it, so the
bootstrap needs no .NET test run. The host is the parity tests' one, without Fory (whose modules are C# generated
code), with std.fs and std.env, for the Windows platform whatever machine writes it.

## D8. The fixed point is checked three ways

- stage2 (CCMEL compiled by CCMEL running as C#-compiled code) equals, byte for byte, what the C# compiler and C#
  writer produce for the same sources (CcmelBootstrapTests).
- stage3 (compiled by stage2, running on FletVm) equals stage2.
- stage4 (compiled by stage3) equals stage3.

FletVm runs natively (Froglet's C backend) in the bootstrap by default when a C compiler is there: on its own virtual
machine tier it would interpret an interpreter, far too slowly for a 4 MB compiler.

## D9. The port catches up with C# where the newly compared files show it behind

Once FLETSH04 and FLETSH02 no longer hid them, 57 repository files and 16 test literals compiled differently in the
port. Two C# features were missing from it, and are now ported in Froglet (no C# compiler change):

- Imported modules' own variables (C# commit 25307c25, then ac6e93de): an imported module may declare non-ref
  variables; they become hidden globals (`$local:` names), set before the entry runs, constant initializers first.
  Compilation/SourceModuleGraph.flet (isModuleLevelStatement) and Compilation/BytecodeCompiler.flet.
- FLET1725: an import of a module Froglet ships but the host does not provide (std.env on a host without it) is
  reported as such, not as a missing file. The surface lists the bundled catalog (`bundledModule` lines: module,
  package, platforms), which only C# can read; SourceModuleGraph.notProvidedHere writes C#'s message.

This is the rule for the compiler from now on: C# stays the bootstrap compiler, and the port follows it where it is
behind; new compiler work goes into the Froglet sources.

## D10. FletVm runs natively with a larger cycle-collector threshold

Profiled with clang's instrumentation (-fprofile-instr-generate on the C that `frog run --native` writes), FletVm
running CCMEL spent its time in the native runtime's cycle collector (froglet_visit_value, froglet_mark_gray,
froglet_scan_black...), not in the interpreter. A collection walks the live graph reachable from its candidate roots;
the adaptive threshold stops at 64 times the default (262 144 roots), so over CCMEL's large, long-lived heap (syntax
trees, symbol tables) collections keep running and the time grows faster than the input: 7 s, 18 s, 87 s for 300,
600 and 1 200 functions. With FROGLET_GC_THRESHOLD=1000000 (an environment setting the runtime already reads) the
same files take 7 s, 12 s and 28 s, with identical output.

The simplest change is the setting, in bootstrap.sh; the runtime is not changed. Raising the adaptive ceiling with
the live heap's size (froglet_gc_adapt in Froglet/Native/froglet-rt.c) is in TODO.md.

## D11. The cycle collector's threshold follows the heap it walks

D10's setting is gone from bootstrap.sh: froglet_gc_adapt (Froglet/Native/froglet-rt.c) now also keeps the next
collection waiting for half as many candidate roots as the last one walked cells, whatever it freed. A program whose
live graph is large (CCMEL's syntax trees and symbol tables) collects less often as it grows, so the cost of a
collection stays proportional to the work between two; a small program keeps the default threshold. The buffer this
adds is at most 8 bytes per cell walked. The 1 200-function file of D10 takes 28 s with no setting (87 s before),
the time FROGLET_GC_THRESHOLD=1000000 gave; the setting is still read and still wins when given.

## D12. CCMEL's language: extensions the C# compiler does not have

CCMEL is where the language now grows (D9's rule). The extensions live in the port (Tools/FletSelfHost), behind a
switch, Syntax/CcmelLanguage.flet: off by default, so that the parity tests still compare the port with the C#
compiler on one language; on in CCMEL (src/Ccmel/Compiler.flet) and in CompileDriver.runCcmelCompileList, which
Tests/Froglet.Tests/Ccmel/CcmelLanguageTests.cs uses to compile and run Tests/Froglet.Tests/Ccmel/programs (each
program printing its .out file). Each extension lowers to bytecode the virtual machines already run, so no runtime
changes:

- `\0` and `\u{X...}` escapes in Strings; Float literals with an exponent (`1e3`, `2.5e-3`).
- `a ?: b`, the same operator as `a ?? b`.
- `<`, `<=`, `>`, `>=` on two Strings, by code point (the order of their UTF-8 bytes; C#'s List.sort orders UTF-16
  code units, which differs only past U+FFFF).
- `import M.a as b` and `import M.{a as b}` (functions, classes, records, enums; a renamed `const` is refused).
- `UInt8(x)`, `Int8(x)`, `UInt16(x)`, `Int16(x)`, `UInt32(x)`, `Int32(x)`: x wrapped into the type's range as a
  two's-complement cast does (a Float truncated first).
- A bare name as a match arm on a subject that is not an enum, `null => ..., n => ...`: the type pattern `T n`.
- Bit operators on Int, `&` `|` `^` `~` `<<` `>>`, with C's precedences (the parser's precedences are the C#
  compiler's times ten to make room); `>>` is arithmetic, a shift count is taken modulo 64. `<<` and `>>` are two
  adjacent angle brackets, so `List<List<Int>>` still parses.

String comparisons and the binary bit operators call a helper written in Froglet that the compiler appends to the
module that needs it, which is then compiled again (CompileDriver.compileSource); `~x` is `-x - 1`. A program that
uses none of them compiles once, exactly as before, which is why CCMEL compiled by itself still gives stage2's bytes.

CCMEL's own sources do not use the extensions, so that the C# compiler still bootstraps it. When they first do, a
seed .fletbc will be versioned and the bootstrap will start from it; that will be its own decision here.

## D13. Three bootstraps: fast on the C# VM, --quick and --full on FletVm

The full bootstrap of D10 took 90 min on 2026-12-10 (stage1 337 s on the C# VM, stage2 2 561 s and stage3 2 447 s on
FletVm native), too long to run after every change. bootstrap.sh now has three modes:

- default, the fast routine: stage1 as before, then stage2.fletbc runs on the C# virtual machine
  (Tests/Froglet.Tests/Ccmel/CcmelStageRunnerTests.cs, given the file by CCMEL_RUN_FLETBC) and writes stage3; requires
  stage2 == stage3 == the C# compiler's bytes. It proves CCMEL's fixed point without FletVm.
- `--quick`: stage2 on FletVm native, stage2 == stage3: the fixed point and FletVm together.
- `--full`: as --quick plus stage3 on FletVm, stage3 == stage4. Required before a merge into main.

FletVm is 7 to 8 times slower than the C# VM on this load (43 min against about 6), although faster on
FletVm/bench/mixed.flet (COMPARISON.md): finding and removing that cost is the next piece of work.

## D14. FletVm keeps the clock but refuses the workers

On 2026-12-10 seven concurrency programs arrived in the corpus (15348a19), and FletVm refused three of them for want
of std.sleep (async-sleep-timers, sync-semaphore-channel) and std.Worker (workers-channels). The clock is ported:
std.now, std.sleep, the timers (deadline order, then creation) and Future.cancel, as FletVirtualMachine.Timers.cs has
them. They are cooperative and run on the machine's one thread, so they change nothing of what a sandboxed run may
reach. The workers stay refused (FLETVM02), and FletVmParityTests lists example-workers-move and workers-channels as
expected refusals. Workers are a host facility a sandboxed mod does not get. A port that ran each worker's function to
its end inside Worker.spawn was written and passed the corpus, and it was dropped for that reason. Its diff is kept
outside the repository, in H:\ccmel-prof\worker-port-2026-12-10.patch.

What bounds a sleep: the instruction budget (FLET5001) counts instructions, and a sleep waits without running any, so
a budget does not bound the wall time of `await sleep(1h)`. The sandbox that matters, a `lowering-code` handler,
runs on the C# virtual machine with the pure part of std only (FletFrogletLowering: no clock, no workers), so a
handler that calls sleep is refused before it runs. FletVm has no sandbox mode of its own; if it ever runs such
handlers, it must be given the same pure host, which has no std.sleep.
