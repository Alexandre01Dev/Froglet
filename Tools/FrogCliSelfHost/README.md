# FrogCliSelfHost: `frog` written in Froglet

> Build with an explicit native FROG seed. Hosted comparisons require an explicit recovered CSFROG. See [native branch instructions](../../HANDOVER-native.md) first.

`src/Cli/` is the command line (`main.flet`, `Commands.flet`); `assemble.sh` (or `assemble.ps1`) lays out the tree
that compiles into `frog`: FletSelfHost's compiler, Ccmel's bytecode writer, FletLlvm's IR emitter under `Llvm/`, and
`Cli/`. Tests: `tests/*.sh`.

## Native builds while working: `--dev`

`frog build --native --dev` is the build to use while working, on a program or on the language itself (`frog run`
builds that way unless given `--release`). On x86-64 Windows, and on a Mac with Apple's processor, the program itself is the
same without `--dev`; elsewhere that is a release build, every unit at `-O2`. The program behaves the same either way. So
does a page's library: `frog build --lib --dev` while working on it. **What you give to others from a Mac: `--release`**
(`frog export` does it by itself), which has clang make the program at `-O2`: slower to build, faster to run.

What `--dev` changes:

- A page's library (`--lib` of a file that asks `std.dom`) is cut into units, as a program is, and keeps those that
  did not change; its `src/` then holds the C wrappers alone. Without `--dev` it is one unit, whose IR stays in
  `src/`. One line changed in an application of 5,000 lines, on a Mac with Apple's processor: 0.65 s with `--dev`, 1.4
  s without, 13 s with `--release`.
- Where clang makes the program (not on x86-64 Windows, nor on such a Mac), its units are compiled at `-O1`
  (`FROG_DEV_OPT=0|1|2` to choose another level). `-O0` halves clang's time on a cold build of the frog (47 s against 91
  s on the author's PC) but makes slower programs (the frog built so took 94 s to compile its own tree, the `-O1` ones
  77 to 84 s): rebuilding the frog, where the front end runs every time and two units compile, costs more than it saves.
- The build cache knows the compiler by a stamp of its sources (`Cli/BuildStamp.flet`, written by `assemble.sh`)
  instead of a SHA-256 of the executable.

What every native build does, `--dev` or not:

- On x86-64 Windows, and on a Mac with Apple's processor, the program is written and linked without clang: `fletobj`
  (`Tools/FletLlvm/runtime/fletobj.c`, shipped compiled in `runtime/prebuilt/`, else compiled once per machine into
  the cache) makes the objects from the IR, all of them in one process (the frog's 258 units: 1.3 s against 266 s),
  and the `.exe`. On Windows the programs are as fast as clang `-O2`'s; on a Mac, a third slower over 37 kernels of
  `Tools/FrogletBenchmarks` (from 0.7 to 3.9 times `-O2`'s time: the maps and the deques, which call the runtime, take
  twice as long), and a whole program about as long. A unit it refuses goes to clang (`--verbose` says which and why);
  `--clang` or `FROG_DEV_OPT` gives every unit to clang, as `--release` does on a Mac. There it links too, and signs
  the program; what it does not know in an object of another compiler, it leaves to Apple's linker, and `--verbose`
  says what. On Linux, x86-64 and ARM64, `FROG_FLETOBJ=1` asks for its objects, not yet tried on a real machine
  (`HANDOVER-fast-native.md`).
- The module the front end compiled goes to the LLVM back end in memory (`Cli/NativeModule.flet`); the bytecode file
  is written only by `build --bytecode`, or beside the units with `FROG_KEEP_BYTECODE=1`.
- Cached function bodies preserve the runtime type checks for arguments and field assignments of type `Any`.
  The front end rebuilds older records on first use. `tests/BodyChecks.sh` checks cold and incremental builds
  with different unit sizes, including an obsolete record with a valid checksum.
- A large program (more than 128 functions) is cut into LLVM units by a hash of each function's name (about 16
  functions a unit, `--chunks`), each unit reading the module's tables through its own table of indices: adding,
  removing or changing a function recompiles its own unit and the initialization unit only.
- The IR of a large program (8,000 instructions to write or more) is written on several threads, `FROG_JOBS` of them,
  16 at most (`writeIr` in `NativeToolchain.flet`, `Tools/FletLlvm/Ir/UnitShares.flet`); the same text as on one.
- A unit whose key (what its IR is written from, and the emitter's identity) is unchanged is reused without writing
  its IR; its object is checked against the SHA-256 recorded when it was compiled.
- On a Mac, when fletobj does not link, Apple's linker is started directly, with the command clang would give it
  (asked once, kept while Xcode, the command line tools, the SDKs and the system are the same versions); a compiler
  you name, or a variable that chooses the tools (`DEVELOPER_DIR`, `SDKROOT`, `TOOLCHAINS`), goes through clang.
- The runtime objects (`-O2`) are compiled once per machine, or come compiled with an install (`runtime/prebuilt/`,
  Windows and Macs with Apple's processor), kept in the cache under a name made from their sources, flags and clang,
  shared by `--dev` and release builds and by every frog with the same runtime; compiled again by themselves when a
  runtime source changes.
- The units compile at once, the largest first, as many as the machine has processors and free memory for (each
  compile's memory estimated from the length of its IR, 512 MB kept free); `FROG_JOBS` sets the number instead.
  On Windows `FROG_STEP_JOBS` makes groups, each its own process, and the environment of `vcvars64.bat` is captured
  once in the cache.
- On Windows, `-o <path>` without an extension writes `<path>.exe` (the output line says so): Windows starts a
  program only by its extension.
- Where fletobj does not link, the link uses lld when it is installed beside clang (`lld-link.exe` on Windows, `ld.lld`
  elsewhere), else clang's default linker; on Windows with `/Brepro`, so that the same objects give the same program,
  byte for byte.

## Compact C libraries

Set `FROG_LIB_OPT=z` for a `build --lib` invocation to favor a smaller library. For example, on macOS or Linux run

```sh
FROG_LIB_OPT=z frog build --lib --shared scoring.flet -o build
```

The compiler passes `-Oz` to clang for the LLVM module, C wrappers and library runtime. The option applies to both
shared and static libraries and takes precedence over `--dev`. Other values leave the usual `-O2` or `--dev`'s `-O1` in
place. In every profile, the linker of macOS removes unreachable code from the shared library (`-Wl,-dead_strip`).
Native programs keep their own optimization settings.

The compact runtime has its own cache entry. Switching profiles in one output folder recompiles the LLVM module
with the requested flags. Repeating a compact build with the same inputs can reuse that module and runtime.
Check the size and speed of the resulting library on your own workload.

## Rebuilding the frog while working on the language

```sh
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev          # rebuild $OUT/frog-next with $OUT/frog
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev --fixed-point
```

`FROG` names another compiler; `--bootstrap` makes the first one from the C# frog. A release frog: the same without
`--dev`.

## Checking a native release

From the repository root, use a working self-hosted compiler and a dedicated output folder:

```sh
FROG=/path/to/frog OUT="$HOME/build/frog-release" Tools/FrogCliSelfHost/selfcompile.sh --verify-release
```

This command rebuilds `frog-next` without the build cache. Both compilers must produce the same bytecode for the
assembled compiler sources. The new executable then runs the tests for counted calls, list transfers and refills,
paired matrix products, record ownership and lifetimes, checked vector additions, integer loops, signed division,
power-of-two remainders, byte streams and files, reversed byte copies, field borrows, integer scans,
ranges, packed appends, periodic slice sums, indirect indices, carries, extrema, numeric slot removal,
periodic exception handlers, local struct calls, enum returns, scalar call checks, bounded remainders,
UTF-8 encodings, byte lookups, native module emission, replayed function bodies and the two build caches.
Each suite has a fresh directory under `OUT/release-check.*`. A failed comparison or suite stops the command with a
nonzero status. The command does not publish artifacts.

Run this check on the target machine before distributing the native compiler. It needs Bash, Python 3, the native
toolchain and GNU coreutils on `PATH`. `--dev` is incompatible with `--verify-release`. The optimization tests check
the emitted code and observable behavior; timing measurements are separate.

## Automatic native optimizations

These transformations run during native code generation. They need no source annotations. The compiler uses
the program's instructions, types and uses of values to decide which transformations are safe. The table lists
the most important conditions and what to test when changing them.

| Operation | When the compiler can simplify it | What has to stay observable |
|---|---|---|
| Repeated integer calls | A pure counted loop from zero to an invariant upper bound, with unit step and no early exit. A sufficiently large input can reuse up to three successful results within one caller. | Arguments still run in order. Short or uncertain cases keep the ordinary body. A failing call never populates the cache. |
| Local struct calculations | A repeated integer call and its helpers use only local, unboxed integer structs. Every field reference and every call target must be known. | A capture, a shared object, recursion, an allocation or an observable write prevents reuse. |
| Periodic sums with a catch | The first period uses the original handler. Only constant, cached errors and a single addition or subtraction per path can repeat. | Check every intermediate sum via its minimum and maximum. Keep the original loop for allocation failures, quotas, tracing, rethrows and `finally`. |
| Integer list copy and reversal | The complete unit-step loop matches, both ranges are valid, elements are packed and no iterator observes the version. Single-element copies use a load and a store. A self-copy can skip the writes at identical offsets. | Keep the final indices and forward copy order. Invalid and negative ranges take the original loop, including writes before an error. |
| Integer list refill | A list or an alias has an explicit removal operation, the fill value is zero and the size grows within the current capacity. | Zero only the new suffix. Advance the iteration version once per added element. Shrinking, a negative size or growth requiring allocation uses the runtime, including partial growth under a quota. |
| Nonnegative remainder | Every incoming divisor is a positive power of two, even if the constants differ. With a nonnegative dividend, the low bits give the remainder. | Preserve zero checks and signed arithmetic when the proof is lost. Changing a caller can invalidate the unit containing the remainder. |
| Record construction and traversal | Transfer an eligible local child only after allocation succeeds. A recursive reader can borrow an unchanged child. | Keep shared, cyclic and dynamically marked references alive. Errors, cleanup and allocation counts stay observable. |
| Packed byte reversal | The two ranges are in bounds, use byte storage and do not overlap. The compiler can reverse blocks of 16 bytes at a time. | Check both layouts before writing, preserve the version and both final indices, and keep the original loop for unsupported aliasing. |
| Appending rows | A simple iteration copies packed scalars or records without references to a distinct list with enough free space. | Increment the version by the number appended. A growing list keeps its partial updates on allocation failure. |
| Minimum and maximum | The list holds dense integers and is nonempty. The generated loop selects signed extrema. | Mixed types, empty lists and floating point use the generic iterator, including its errors and rounding. |
| Linear search and indirect reads | For a pure comparison, up to four adjacent values can be read together. Some indirect loops can check bounds at entry. | Stop at the first mismatch. A short list, a negative index or an uncertain bound keeps the original checked path. |
| Periodic slice sums | Read-only slices repeat with a known positive period. The first period establishes the change and the intermediate extrema. | Skip whole periods only if the shift and all intermediate sums fit. Run the remainder in order. |
| Carry propagation | A straight-line loop over packed integers splits values by the same power of two. | Check the inputs and signs before committing a step. Resume the checked loop at the first uncertain step. |
| Removing a numeric SlotMap value | After the runtime verifies the handle, the last dense word can move into the hole without releasing a child. | Update the moved slot, version and free list. Retire a slot at generation 2,147,483,647. `FROG_LONG_TESTS=1` enables the full lifetime test in `SlotLookups.sh`. |
| Direct calls returning a two-variant enum | Use the variant to recover a payload tag when every return proves it. A module literal can outlive a local binding. | `EnumReturns.sh` checks mixed payloads, propagation, aliases, wrong arguments and failures before construction. |
| Short scalar calls | Check arguments statically only for exact scalar types. Omit the status check only when the entire function is proven safe. | `ScalarCallStatus.sh` covers indirect calls, range checks, overflow, effects and separate compilation. |
| Bounded integer arithmetic | Replace division by a positive constant with a comparison when the dividend proves the quotient is zero or one. Omit an overflow or width check only when the incoming bounds prove the sum, product or conversion fits. An immediate addition may use the product's upper bound within the same basic block. | `BoundedRemainders.sh` covers loop updates, multiply-add in both orders, joins, widening, effects, zero divisors, signed inputs and changes across units. |
| UTF-8 bytes | Encode directly into a byte list when the representation is proven on Apple ARM64. Keep the ordinary allocation under quotas or failure injection. | `Utf8Bytes.sh` checks Latin-1, UTF-16, unpaired surrogates, aliases, joined sites and errors. |
| Byte lookups | Append runs of checked table results within existing capacity. Resume at the next unhandled element for a rejection or growth. | `ByteLookup.sh` checks aliases, changes to the table, iteration versions, invalid values and partial writes. |

`Ir/PairedProducts.flet` recognizes a matrix-vector product followed by its transpose using the same pure
coefficient function. Both loop bodies and the coefficient must be visible together. Before writing anything,
the generated code checks the size, list lengths, disjoint storage and input magnitudes. The compiler bounds
the intermediate arithmetic and rules out zero divisors. Otherwise it keeps the original two traversals.
Each sum starts at positive zero and accumulates terms in the original order. For identical rows the compiler
computes the dot product once and copies its result. For identical columns it does the same on the transpose.
When both indices matter, only the unfinished suffix of the intermediate list may temporarily hold coefficients.
All three paths require a size between 64 and 1,048,576, inclusive.

To run a focused check, pass the absolute compiler path and an existing scratch directory:

```sh
bash Tools/FrogCliSelfHost/tests/PairedProducts.sh /path/to/frog "$TMPDIR"
bash Tools/FrogCliSelfHost/tests/ListZeroFill.sh /path/to/frog "$TMPDIR"
```

For performance comparisons, use the same sources, inputs, compiler options and target. Verify outputs first.
Measure fresh processes after warm-up, alternate the order and compare medians for elapsed time, cycles,
instructions and peak memory separately. Include small inputs, values on both sides of each size cutoff and
overlapping lists. Lower instruction counts alone do not establish a time saving.

### Files available to a virtual example

In `frog examples check`, a folder example can import local Froglet modules
such as `pond/weather.flet` from `main.flet`. Each directory name must be a
lowercase module identifier. The runner checks each new directory and nested
file before opening it and rejects links and pipes there. In addition to
`.flet` sources, a disk example can include `.fletx`, `.moss`, `.css`, `.html`,
`.dew`, `.csv` and `.toml` files with simple identifier names. `Cargo.toml`
and `pyproject.toml` are excluded. For a compile-only example with
`expectExit: 1`, if `main.flet` succeeds, the runner checks `main.fletx`
when present on a separate Web host. This never launches the page.

Use `frog examples check Site/examples --pages --json` to check all disk examples
with a companion `main.fletx`, including runnable examples. The `web` rows report
`compiled` for a successful check or a matching expected page rejection.
`main.flet` must compile first, even when both files have the same error.
The check never runs the console program, the page or command examples.
It ignores runtime output expectations. Check those separately with the default
VM command. `--pages` and `--tiers` are mutually exclusive. You can also
name the companion `main.fletx` directly. Page discovery skips Markdown,
inline manifests, folders without a pair and the inputs of command examples.

Keep the directory unchanged during the check. A nested `project.pad`
does not grant permissions. Up to 32 module directories and eight directory
levels are allowed. The usual 16-file and text limits apply to the entire
example. Inline `coderun-examples/1` file maps still use simple filenames.

A literal `project.pad` can select an existing source directory or direct local
packages pinned by `frog.lock`. The package names, versions, paths and source
directories must match the checked files. The runner never installs packages.
A standalone project may select an edition, platforms, `include std`, restrictions,
a literal `blackbox` block or `startup = "main.flet"`. A successful VM run with
`expectCodes` can document compiler warnings. Its `result.warningCodes` lists
those codes separately from stdout and stderr. Warnings cannot satisfy an
expected failure. A literal `replace { source = local }` can redirect an
import when both names refer to top-level `.flet` files already in the
example. Qualified names, `std`, `main` and missing files are excluded.

An example can also teach a module language. For `languages { say = "word.fgram" }`
and `include "text.say" as words;` in `main.flet`, put both files next to
`project.pad`. Use lowercase identifiers for the stem and the extension.
Only direct path imports in `main.flet` select extra sources. The grammar
must stand alone: no `extends`, `include`, `runtime`, kernel or operation
loaded with `from`. The existing CSV and TOML inputs can use
`languages { csv = "interop.csv"; toml = "interop.toml" }`. The console VM
uses the compiler's built-in surface without installed language bundles or
external compiler tools. The debugger retains its own host.

For a single `main.flet` on disk with `run: false` and no `project.pad`,
the native console checker may read signatures from an installed Python
standard library, the JDK (`java.*`) and .NET reference assemblies (`System.*`).
Only dotted identifiers up to 128 characters are eligible. Python virtual
environments and third-party packages are excluded. This does not start
another language's runtime, import foreign source files or grant the example
access to the machine. Missing libraries still produce diagnostics.

Unsupported project metadata stays outside
the temporary folder. For `expectExit: 1`, the runner can still diagnose invalid
literal settings and unregistered auto-includes in memory, using the checked
text for the source excerpt. This does not activate the rejected manifest.
Manifests with bindings or computed startup are excluded from this extra check.
No computed settings, permission grants or extensions are
copied. Project files share the source file count and size limits.

Choose a trusted starting directory. Discovery skips linked subdirectories.
The runner checks `example.json`, `expected.txt` and `stdin.txt` before
reading them, including their physical size. Each must be a regular file
of at most 65,536 UTF-16 code units. An unreadable expectation fails the
check. Markdown and `coderun-examples.json` documents have a separate
limit of 4,194,304 units. The path checks and the reads are separate
operations; do not modify the tree concurrently. Command examples start
another compiler process and should only be used with trusted projects.

The virtual example gets a fresh empty list from each `std.cli.args()` call.
`std.cli.eprint` goes to the report's `stderr`, separately from the program
output matched against `expected.txt`. Neither operation accesses the
compiler's own command line or terminal.

`std.platform.name()` in the VM returns the compiler's selected platform.
Use `frog examples check path --target web` to select Web implementations
of modules, `when platform` branches and `std.platform` constants. The
console example still runs in the isolated VM with its usual budget and
host restrictions. This command does not start a browser or provide DOM
services. It skips command examples. Use `--pages` separately to compile
companion pages without executing either entry.

The console VM uses the desktop form factor and has no trace recorder.
Trace annotations still evaluate their arguments, `trace.report` returns
`false`, and compiler-lowered `trace.measure` bodies execute with the same
instruction limit and error handling as the surrounding program.
There is no attached page host: `std.system`, `std.project` and `std.unbound`
report `available() == false` and their requests raise `FLET3006`.
An actual DOM operation raises `FLET3301`. Importing a library with unused
page functions is safe. No request reaches the compiler's host.

An expected compiler report includes the diagnostics in order, source
locations, underlines, hints and summary. `result.stderr` always shows
the isolated run. The checker also recognizes two complete transcripts:
`project` omits the final `frog brief` reminder, as in a project with an
agent guide; `guided` gives a singular or plural count followed by the
first available `frog explain` example or the `frog check` suggestion.
The checker regenerates the entire report from the diagnostics and the
explanation catalog. A match in either format sets `result.compilerTranscript`.
It does not change the required exit status, codes or stdout.

Use `frog examples check Site/examples --transcripts site --json` for the
site's published examples. The default is `--transcripts cli`. The site
starts each location arrow at column three in isolated and project reports.
Excerpts and guided reports keep their usual alignment. The checker uses
only the selected layout and keeps the original stderr in the JSON report.
`compilerTranscript: "site"` identifies an isolated report whose rendering
differs. For a companion `main.fletx`, this mode checks module availability
as in a Web build and uses the `check` summary, without a run command's
repair footer. It also works with `--pages`. The console is checked first.

An example with `expectExit: 2` can document stdout alone or follow it
with the uncaught error. A short transcript ends with `CODE: message` and
a newline. A full transcript includes the `error CODE: message` header,
source location, excerpt, underline and summary. The runner compares the
entire transcript exactly after CRLF conversion. Output written explicitly
to stderr cannot stand in for an uncaught error.
