# What Froglet guarantees, and what it does not

A program that `frog check` accepts has been checked for some mistakes and not for others. This page says which, per
backend, so that a reader (a person or an agent) knows what is left to test, and what to review by hand: `frog audit`
lists, file and line, the places a project trusts without checking (`Examples/Froglet/audit/README.md`).

How each line was checked is written after it:

- **[test]**: a case of `Tools/FrogCliSelfHost/tests/Guarantees.sh`, named in brackets, run with the frog written in
  Froglet on the date of this page (2026-12-19, Linux): the program is refused by `frog check` with that code, or it
  compiles and `frog run` (native) ends with that code or prints that output.
- **[handover]**: a probe of an earlier step, run then and not again here; the handover is named.
- **[code]**: read in the source, not run; the file is named.
- **[not checked]**: believed, not shown.

"The compiler" below is the one written in Froglet (`Tools/FletSelfHost`, inside `frog` built from
`Tools/FrogCliSelfHost`). The C# compiler is frozen: it differs in places, listed at the end.

## The backends

| Backend | Made by | What this page knows of it |
|---|---|---|
| native | `frog run`, `frog build --native`: the bytecode compiled to LLVM IR, then by clang, linked with the C runtime | every [test] line runs here |
| FletVm | `frog build --bytecode`, then `Tools/FletVm` | [handover] only: the FletVm binary of the machine did not start (a library of its native tier was missing) |
| web | `frog build --target web` | [handover] only |
| JVM | `Tools/FletJvm` on a `.fletbc` | a subset by design; [handover] only |
| C# engine (frozen) | `Tools/FrogCli`, its VM, IL and C backends | the bootstrap, and the engine the evaluation grader runs; [handover] only |

What the compiler refuses is the same for every backend: each build starts with the same check (`compileEntry` in
`Tools/FrogCliSelfHost/src/Cli/Commands.flet`) [code]. What differs is what happens when a program that compiled runs.

## What a program that compiles is guaranteed

The types. A value of the wrong type is not stored, passed or returned: `Int n = "three"` is FLET1215
[test: wrong-type]; a Float given to an Int parameter is FLET1216 (`Tools/FrogCliSelfHost/tests/Watch.sh`, step
"declaration"). A member that does not exist is refused, with its Froglet name when there is one: `s.size()` is
FLET1218, "Froglet's is 'length'" [test: unknown-member].

No null where none is declared. A `String?` is not a `String`: storing one is FLET1215 [test: null-to-plain], and so
is storing `null` [test: null-literal]. After `if (s != null)` the value is a `String` and runs [test:
null-narrowed]. The exception, below: a function that ends without `return` (native).

No silent wrong number. An Int that overflows ends the program with FLET2003 instead of wrapping [test: overflow]. A
Float too large for an Int ends it with FLET2009 instead of giving a wrong Int [test: float-to-int]; the native
runtime was aligned on the VM for this (HANDOVER-p3-backend-gaps.md) [handover].

No unchecked cast. `as` is checked when it runs: a wrong one ends the program with FLET2012, naming both types [test:
cast]. There is no unchecked conversion in the language.

Late failures refused (step P3.1, HANDOVER-late-failures.md): constructs that compile and then fail whenever they run
are refused when compiling, for every backend:

| Construct | Code | |
|---|---|---|
| a String's slice, `s[1:3]` | FLET2503, with `s.substring(1, 2)` written | [test: string-slice] |
| `w.substring(k, w.length)`, `k` a literal of 1 or more | FLET3002 | [test: substring-past-end] |
| `"text" + n`, `n` a local `var` of a function that never holds a String | FLET1224 | [test: join-never-string] |
| `"text" + n`, `n` a top-level or captured `var` that never holds a String | FLET1224 | [test: join-at-top-level] |
| an Int or a Float divided by the literal `0` (outside a `try` body) | FLET2002 | [test: divide-by-literal-zero] |
| `s[i] = c` on a String | FLET2503 | [handover: gaps-after-p3] |
| a Set read by index or slice | FLET2503 | [handover] |

Capabilities. An installed package that reaches a host module needing a capability its manifest does not declare, or
`frog.lock` does not grant, is refused with FLET1736 (`Tools/FletSelfHost/Compilation/SourceModuleGraph.flet`,
`checkCapabilities`, `allowedCapabilities`) [code]. The project's own code is held to its `project.pad` too: a host
module whose capability no `capability` line grants is refused with FLET4202, one its `capabilities` line does not
declare with FLET1736 (`checkCapabilities`) [test: refused: a host module whose capability...]. An extern needs the
host's permission (FLET1850), its library listed in `project.pad` as `native` (FLET1851), `ffi` in its `capabilities`
line when there is one (FLET1736) and no `forbid ffi` (FLET1739) (FROGLET_SPEC.md)
[test: `Tools/FrogCliSelfHost/tests/Extern.sh`].

## What still fails when it runs

These compile, because whether they fail depends on the values. Each ends the program with its code (a `try` can
catch it and read `e.code` [handover: p3-backend-gaps]); none gives a wrong value instead (native [test]).

| Failure | Code | |
|---|---|---|
| a Map read with a key it does not hold, `m[k]` (use `m.get(k)`, which gives `T?`) | FLET2502 | [test: map-key] |
| an Int divided by a variable that is 0 | FLET2002 | [test: divide-by-variable] |
| a List index outside the list | FLET2501 | [test: list-index] |
| a cast to the wrong type | FLET2012 | [test: cast] |
| an Int that overflows; a Float outside the Int range given to `Int(...)` | FLET2003, FLET2009 | [test: overflow, float-to-int] |
| `substring(start, length)` past the end (the second argument is a length, not an end) | FLET3002 | [test: substring-bounds] |
| a file that cannot be read, and the rest of I/O | FLET3005 for a read | [test: read-missing] |

The same codes and messages on FletVm and native for the run-time failures probed by step P3.3 (a missing Map key, a
List index, a collection changed while iterated, a cast, `Int(x)` of a huge Float) [handover:
HANDOVER-p3-backend-gaps.md].

## Known gaps: what compiles and should not, or runs differently per backend

| Gap | Where | |
|---|---|---|
| A function with a return type that ends without `return` gives `null` natively and goes on (an `Int` holding null); the VMs stop with FLET2006 | native, web; VMs fail | [test: end-without-return], VMs [handover: late-failures] |
| An argument, or a value for a class's field, that comes from an `Any` and is not of the declared type is taken as it is natively; the VMs stop with FLET2005 or FLET2403. An `extern` checks its arguments natively too | native; VMs fail | extern: `Tools/FrogCliSelfHost/tests/Extern.sh`; the rest [not checked by a test] |
| A Future nobody awaits compiles (warning FLET1961); its failure, if any, is lost | all | [test: future-not-awaited] |
| `s[i]` on a String: a one-letter String natively and on the web, FLET2503 on the VMs (`frog check --bytecode` refuses it) | per backend | [handover: late-failures, gaps-after-p3] |
| An untyped lambda where a typed function is expected: runs natively and on the web, FLET2006/FLET2005 on the VMs (`frog check --bytecode` refuses it) | per backend | [handover: late-failures, gaps-after-p3] |
| Printing an object without `toString`: `<Box #1>` on the VM, FLET9032 natively | native | [handover: p3-backend-gaps] |
| Workers (`std.parallel`, `std.pool`) are refused by FletVm (FLETVM02) | FletVm | [handover: p3-backend-gaps] |
| FletJvm compiles a subset: Maps, closures, enums, generics, casts, futures are refused when compiling (FLETJVM1001) | JVM | [handover: p3-backend-gaps] |
| The frozen C backend: a global stored after the first top-level call reads as `Any` (FLETC1510); an optional record in a module global read back as null | C# C backend | [handover: fletx-moss] |
| A program with an `extern` is refused as a bytecode file, a web page or a C library (`--bytecode`, `--target web`, `--lib`: CCMEL04) by the frog written in Froglet; `frog run`, `frog test` and `frog build` of a native program call it | bytecode, web, C library | `Tools/FrogCliSelfHost/tests/Extern.sh` |

## What is trusted, not checked

- **Foreign code.** An `extern` function's signature, a handle's release function, `import java` / `import python`,
  and `.fleti` interface files are taken as written: the compiler cannot see the other side. `frog audit` lists each
  one with its file and line, and `audit.lock` records which a reviewer accepted.
- **The C runtime.** Native programs link the runtime written in C (`Froglet/Native/froglet-rt.c`,
  `Tools/FletLlvm/runtime/fletllvm-full-rt.c`, as `Tools/FrogCliSelfHost/src/Cli/NativeToolchain.flet` looks them
  up) [code]. Its own correctness is tested by the backend suites, not proved.
- **The toolchain.** clang and the linker (LLVM) for native builds; the browser's JavaScript engine for the web; the
  JVM for FletJvm.
- **The frozen C# compiler.** It is the bootstrap the self-compiled frog descends from (HANDOVER-p2-native-parity.md),
  and the engine the evaluation grader runs. It accepts and refuses differently: it refuses a condition without
  parentheses (HANDOVER-bare-conditions.md), `repeat`, `padStart` and `String * Int`, which the compiler written in
  Froglet accepts (HANDOVER-evals-repair.md) [handover].
- **What `project.pad` says and the compiler does not read.** The compiler written in Froglet reads `syntax`,
  `syntax.deny`, `extensions`, features, `contracts`, `edition` and the `capability` and `capabilities` lines; it does
  not read `forbid` lines or dependencies (`Tools/FletSelfHost/ProjectSystem/FletProjectManifest.flet`, "Not ported")
  [code]. A `forbid` line is therefore not enforced by this compiler [not checked by a test].
- **`@allow(CODE, reason: ...)`** silences an analyzer's diagnostic at that place (FROGLET_SPEC.md) [not checked];
  `frog audit` lists each one.
- **Repairs.** `frog check` and `frog fix` apply a repair only when it is certain; a repair "to check" is printed, never
  applied (`Tools/FrogCliSelfHost/src/Cli/Fix.flet`) [code; tests: `CheckFixes.sh`, `Fix.sh`].

## Not done

- FletVm, the web and the JVM were not run for this page: their lines come from the handovers named.
- Nothing was run on Windows or macOS.
- The `forbid` and `@allow` lines and the extern permission codes (FLET1850, FLET1851) are not shown by a test here.
- `frog check --watch` checks less than `frog check` between whole checks: the analyses across functions do not see
  the bodies of the files it did not check again (`Tools/FrogCliSelfHost/src/Cli/Watch.flet`).
