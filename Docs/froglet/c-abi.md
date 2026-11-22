# Froglet as a C library: `frog build --lib` and its ABI

`frog build --lib` compiles a Froglet module's exported functions through the native C backend into a C library
that Rust, C, C++, Go, Python or Swift can call: a static library, a shared library, and a public header. CCMEL, the
native runtime (`Froglet/Native/froglet-rt.h`), is compiled in; the library needs libc and libm and nothing else.

This page is the contract. The decision is Part H of `LILLYFRAME_PLAN.md` (§7d); the implementation is
`Froglet/Compilation/C/FletCLibrary.cs` (the mapping, the header, the wrappers), `Froglet/Native/froglet-rt-lib.h`
(the boundary inside the library) and `Tools/FrogCli/Cli.Build.cs` (the command). The example is
`Examples/Froglet/c_library/`.

## Quick start

```flet
// scoring.flet
/// Ten points a hit, three off a miss.
export fun score(hits: Int, misses: Int): Int {
    return hits * 10 - misses * 3;
}
```

```bash
frog build --lib scoring.flet
```

```text
build/scoring.h           the public header
build/libscoring.a        the static library (scoring_static.lib on Windows)
build/libscoring.dylib    the shared library (libscoring.so on Linux, scoring.dll on Windows)
build/src/                the C sources, to build the library yourself for another platform
```

```c
#include "scoring.h"

scoring_runtime *runtime = NULL;
if (scoring_runtime_create(&runtime) != SCORING_OK) { /* read scoring_error_message(runtime) */ }
int64_t points = 0;
if (scoring_score(runtime, 7, 2, &points) == SCORING_OK)
    printf("%lld\n", (long long)points);              /* 64 */
scoring_runtime_destroy(runtime);
```

```bash
cc -std=c11 -I build main.c build/libscoring.a -lm -o scores
```

## The command

`frog build --lib [file.flet] [--static | --shared] [-o <folder>] [--name <name>] [--cc <compiler>]`

- Without a file, the project's library module `<name>.flet` (the module `frog publish` checks).
- `--static` or `--shared` builds only that kind; both by default.
- `-o` / `--output`: the folder, `build/` beside the module by default. Only the files the build makes are replaced.
- `--name`: the library's C name, the prefix of every symbol. By default the project's name, else the file's, made a
  C identifier (`My-Lib` → `my_lib`).
- `--cc`: the C compiler. Otherwise `FROGLET_CC`, then `CC`, then the first of `clang`, `gcc`, `cc` on the PATH —
  the same order `frog run --native` and the benchmarks use.

The library is compiled with `-std=c11 -O2 -fvisibility=hidden -fPIC`, the build folder mapped away
(`-ffile-prefix-map`); the shared library is linked with local symbols stripped (`-Wl,-x` on macOS, `-s`
elsewhere), an `@rpath/` install name on macOS and a soname on Linux. The static archive is made deterministically
(`ZERO_AR_DATE=1` for Apple's `ar`, the `D` modifier for GNU and LLVM `ar`; an `llvm-ar` beside `--cc` is preferred).
**Two builds of the same module with the same compiler are the same bytes**, whatever folder they ran in: the
generated files hold no timestamp and no path but the module's file name.

## What is exported

Every `export fun` of the module, and the records and enums their signatures use. A function that is not exported is
compiled in if an export calls it, and is never visible. `export extern` declarations are C functions already and are
not wrapped. Every name is prefixed with the library's: `export fun score` is `scoring_score`, `record Jump` is
`scoring_Jump`, and its variant `Medal.Gold` is `scoring_Medal_Gold`. Froglet names are kept as written (`safeDiv`
stays `scoring_safeDiv`); a parameter named like a C keyword or one of the wrapper's own names (`runtime`, `result`)
gets a trailing `_`.

An exported overload set (FROGLET_SPEC.md §10) gives each overload its own symbol, with a readable suffix built from
its Froglet parameter types (`FletOverloadNames.ReadableIdentifier`): `export fun area(shape: Circle)` and
`export fun area(shape: Square)` become `geo_area_circle` and `geo_area_square`, and `area(width: Float, height:
Float)` becomes `geo_area_float_float`. A name declared once keeps its plain symbol. The header's comment above each
function shows its Froglet signature, so the C caller sees which overload a symbol is. An explicit symbol for an
overload is not available yet.

Only the exported functions, the handle types' `_retain`/`_release`, and the runtime's six functions are visible:
everything else, CCMEL included, is `static` in the library's one translation unit (`FROGLET_RT_PRIVATE`), so two
Froglet libraries in one process never share or clash over a pool, even linked statically. A test checks the symbol
tables with `nm`.

## The mapping

| Froglet | C parameter | C result (last parameter) |
|---|---|---|
| `Int` | `int64_t` | `int64_t *result` |
| `Float` | `double` | `double *result` |
| `Bool` | `bool` (`<stdbool.h>`) | `bool *result` |
| `Int8` … `Int64`, `UInt8` … `UInt64` | `int8_t` … `uint64_t` | the same, by pointer |
| `Float32`, `Float64` | `float`, `double` | the same, by pointer |
| `String` | `const char *name, size_t name_length` | `<lib>_string *result` |
| a record of scalars (and of such records) | `<lib>_Point` by value | `<lib>_Point *result` |
| an enum without payloads | `<lib>_Color` (`int32_t`) | `<lib>_Color *result` |
| a class, a list, a map, any other record or enum | `<lib>_Counter *` | `<lib>_Counter **result` |
| `Result<T, E>` (a return type only) | — | `T`'s result; `Err` is the status `<LIB>_ERR` |
| `Void` (no return type) | — | no result parameter |

Every function's first parameter is the runtime, then the Froglet parameters in order, then the result pointer, which
may be `NULL` to ignore the result (a string or a handle is then released at once). The result is cleared before
anything can fail, so a failed call leaves nothing to free.

```c
scoring_status scoring_banner(scoring_runtime *runtime, const char *name, size_t name_length, int64_t points,
                              scoring_string *result);
```

### Status and errors

Every function returns `<lib>_status`, an `int32_t`:

| Status | Value | Meaning | `<lib>_error_code()` |
|---|---|---|---|
| `<LIB>_OK` | 0 | the call succeeded | `""` |
| `<LIB>_ERR` | 1 | the function returned `Result.Err(e)` | `e`'s code if `e` is an `Error`, else `""` |
| `<LIB>_FAILED` | 2 | the Froglet code failed: a `throw`, or a runtime error | the VM's code: `FLET2002`, `FLET2003`, or the program's own (`throw Error("JUMP_FOUL", …)`) |
| `<LIB>_MISUSE` | 3 | the caller broke the contract | `FLETC1517` |

`<lib>_error_message(runtime)` is the message, NUL-terminated UTF-8, valid until the next call on the runtime: the
VM's text for a runtime error, the thrown `Error`'s message, the `Err` payload's text (`str(e)`, a String as itself).
The codes are the virtual machine's, so a program and its tests compare them as they would on the VM.

`<LIB>_MISUSE` is everything the library can detect that the caller did wrong, and it never becomes undefined
behaviour: a `NULL` runtime (then no message can be recorded and the status alone says so), a runtime of another
library or already destroyed, a `NULL` handle or one of another type or released, a handle from a destroyed runtime,
text that is not UTF-8 (or `NULL` with a non-zero length), an enum value outside its variants, a second runtime while
one is alive. What C cannot detect — a pointer to freed memory, a buffer shorter than its length — stays the caller's.

### Strings

A String goes in as UTF-8 bytes and a length; it need not end with a NUL and may contain one. The decoder is strict:
an overlong form, a surrogate, a code point above U+10FFFF or a truncated sequence is refused with `<LIB>_MISUSE`
rather than replaced, so a String never holds characters the caller did not write. A String comes out as a
`<lib>_string`:

```c
typedef struct scoring_string { char *utf8; size_t length; } scoring_string;
void scoring_string_free(scoring_string *string);   /* frees and empties it; NULL and empty are ignored */
```

`utf8` holds `length` bytes followed by a NUL (for `printf`; the length is the truth when the String contains a NUL).
It is allocated by the library and must be freed with `<lib>_string_free`, never with the caller's `free` (on Windows
the two may be different heaps). A lone surrogate, which a Froglet String can hold, is encoded as U+FFFD, as `print`
writes it.

### Records

A record whose fields are all scalars, or records of scalars held inline, is a C struct passed and returned by value,
with the Froglet field names and types:

```c
typedef struct scoring_Jump { int64_t distance; int64_t height; bool clean; } scoring_Jump;
```

The struct is laid out by C's rules from the declared field types, so `#[repr(C)]` in Rust and a ctypes `Structure` in
Python mirror it field for field. A record holding a String, a list, a nullable field or a class is a handle instead.

### Enums

An enum without payloads is an `int32_t` holding its variant's index, with one constant per variant:

```c
typedef int32_t scoring_Medal;
enum { scoring_Medal_Gold = 0, scoring_Medal_Silver = 1, scoring_Medal_Bronze = 2, scoring_Medal_None = 3 };
```

A value outside the variants is `<LIB>_MISUSE`. An enum with payloads is a handle.

### Handles

Everything else — a class instance, a list, a map, a record or enum that is not a plain struct — is an opaque handle,
a pointer to an incomplete struct per Froglet type, with its own count:

```c
typedef struct scoring_Counter scoring_Counter;
scoring_Counter *scoring_Counter_retain(scoring_Counter *handle);   /* one more owner; returns the handle */
void scoring_Counter_release(scoring_Counter *handle);              /* one owner less; the last frees it */
```

A function returning one gives the caller one count; passing a handle lends it for the call. Handles are references
with Froglet's semantics: two handles to one instance see each other's changes. A parameter accepts a handle of its
own type, or of a subclass for a class. Destroying the runtime releases the Froglet value of every handle still alive
— no cell outlives the runtime — and leaves each handle a shell that only its release frees; passing it to a function
then is `<LIB>_MISUSE`.

### Result

A `Result<T, E>` return type returns `T` the way `T` returns, and `Err(e)` becomes `<LIB>_ERR` with `e`'s code and
text in the runtime. A `Result` parameter is refused: an `Err` has no C counterpart to pass.

```c
int64_t value = 0;
switch (parse_number(runtime, "", 0, &value)) {
case PARSE_OK:  printf("%lld\n", (long long)value); break;
case PARSE_ERR: printf("refused: %s\n", parse_error_message(runtime)); break;   /* "empty" */
default:        printf("failed: %s\n", parse_error_code(runtime)); break;
}
```

## The runtime

```c
scoring_status scoring_runtime_create(scoring_runtime **runtime);
void scoring_runtime_destroy(scoring_runtime *runtime);
const char *scoring_error_code(const scoring_runtime *runtime);
const char *scoring_error_message(const scoring_runtime *runtime);
int32_t scoring_abi_version(void);   /* SCORING_ABI_VERSION: 1 */
```

A runtime handle is needed, for four reasons. The module's top-level code — its globals' initialisers — must run once
before any export reads a global, and can fail; the error of a call needs somewhere to live that the caller can read;
the globals, the handles and the cycle collector's buffer must be released at a moment the caller chooses, which is
what lets a test prove no cell is left; and it keeps the ABI the same the day CCMEL holds per-instance state.

- `create` runs the top-level code. On failure `*runtime` is still set (unless memory ran out, then `NULL`) to a
  runtime that holds the error and refuses every call: read the error, then destroy it — the contract of
  `sqlite3_open`.
- **One runtime at a time per library**: the globals are the library's translation unit's. A second `create` while one
  is alive returns `<LIB>_MISUSE` (and a runtime to destroy). After `destroy`, a new `create` starts afresh and runs
  the top-level code again.
- **One thread at a time**: CCMEL's counts are not atomic and its pools are not locked, as on the VM, where a runtime
  belongs to the thread that drains its scheduler. Any thread may call, one at a time.
- After every call, as when a native program's entry point returns, the cycles the call left are collected.
- Untrusted code does not belong in a native library: it runs on the VM under an instruction budget, or in WASM
  (Part H). A library is code the embedding program trusts.

A library built with `-DFROGLET_TRACK_ALLOCATIONS` also exports `<lib>_debug_live_cells()`, the Froglet cells alive,
which is 0 once the runtime is destroyed; the tests use it.

## Refusals: FLETC1515 and FLETC1516

A signature that cannot cross is refused when the library is built, never discovered at run time. Each refusal names
the function, its line and the parameter, and every one is reported, not only the first:

```text
error: 'maybe.flet' cannot be built as a C library
  [FLETC1515] The exported function 'pick' (line 1): parameter 'value' is 'Int?', a nullable type, which has no C
  mapping yet: a handle would be NULL, a scalar would need a flag beside it. Export a function taking or returning
  the type itself.
```

FLETC1515: a nullable type (`Int?`, `Point?`), `Any`, a function value, a parameter without a declared type, a `ref`
parameter, a generic or `async` function, a `struct` (copied on assignment, which a handle cannot be), a `Result`
parameter. FLETC1516: a module that exports nothing, a library name that is not a C identifier, two names that would
be one C symbol (a function `runtime_create`, say). A function the C backend itself cannot compile is refused with
the backend's own FLETC15xx, the same `frog run --native` reports. `frog explain FLETC1515` describes each.

## Calling from other languages

**C++**: the header has `extern "C"` and compiles as C++ (a test compiles it with `-Werror`).

**Python**, with `ctypes` only (`Examples/Froglet/c_library/scoring.py`):

```python
library = ctypes.CDLL("build/libscoring.dylib")
library.scoring_score.restype = ctypes.c_int32
library.scoring_score.argtypes = [ctypes.c_void_p, Jump, ctypes.POINTER(ctypes.c_int64)]
```

**Rust**, with no crate (`Examples/Froglet/c_library/rust/`): an `extern "C"` block mirrors the header, `#[repr(C)]`
structs mirror the records, and `build.rs` links `libscoring.a` by its path (so the linker does not pick the dylib
beside it). `cargo run --offline` builds it.

```rust
#[repr(C)] struct Runtime { _private: [u8; 0] }
#[repr(C)] #[derive(Clone, Copy)] struct Jump { distance: i64, height: i64, clean: bool }
extern "C" {
    fn scoring_runtime_create(runtime: *mut *mut Runtime) -> i32;
    fn scoring_score(runtime: *mut Runtime, jump: Jump, result: *mut i64) -> i32;
}
```

**Go**, with cgo: `// #cgo LDFLAGS: -L${SRCDIR}/build -lscoring -lm` and `// #include "scoring.h"` above
`import "C"`, then `C.scoring_score(runtime, C.scoring_Jump{distance: 120}, &points)`.

**Swift**: the header as a bridging header — `swiftc -import-objc-header scoring.h main.swift libscoring.a` — or a
module map over it (`module Scoring { header "scoring.h"; link "scoring"; export * }`). The runtime and handles are
`OpaquePointer`s, a record a Swift struct (`scoring_Jump(distance: 120, height: 30, clean: true)`), a status an
`Int32`: `var points: Int64 = 0; scoring_score(runtime, jump, &points)`.

C, C++, Python, Rust and Swift are tested here; the Go recipe is the standard cgo one, not yet run by a test.

Other platforms: the library is built for the machine `frog` runs on. `build/src/` holds the one translation unit and
CCMEL's three files; any C11 compiler builds them for another target
(`cc -std=c11 -O2 -fvisibility=hidden -fPIC -c scoring.c`). On Windows, define `<LIB>_STATIC` when linking the static
library; the DLL exports with `__declspec(dllexport)`. The Windows path is written but not yet tested on Windows.

## Sizes

The example library (`Examples/Froglet/c_library/scoring.flet`, six exported functions with a record, an enum,
strings, a throw and a division), measured on 2026-11-21 on macOS arm64 with Apple clang 21, `-O2`:

| File | Size | Stripped |
|---|---|---|
| `libscoring.a` (one object: code 30 000 B, data 400 B) | 45 176 B | 43 200 B (`strip -S`) |
| `libscoring.dylib` (already linked with `-Wl,-x`; 16 KiB pages) | 67 584 B | 67 584 B |
| the C caller `main.c` linked against `libscoring.a` | 86 568 B | 83 888 B |
| an empty C program, for comparison | — | 16 816 B |

So the whole runtime plus the module costs about 30 KB of code, and about 67 KB in a stripped executable once pages
are counted. Most of it is CCMEL's string and display code, which a module without strings still links.

## How it is tested

`Tests/Froglet.Tests/CLibraryTests.cs`: each mapping and each refusal on the generated header; a differential test
that builds the ABI test library, compiles a caller against the header with `-Wall -Wextra -Werror` under ASan and
UBSan (`-fno-sanitize-recover`) — as C, and again as C++ linked with the library compiled as C — calls every export — scalars and exact widths, strings with accents, CJK, an emoji
and a NUL, records by value and nested, enums, `Result`, a throw, overflow and division by zero, handles retained and
released, every kind of misuse — and compares each answer with the virtual machine's, then checks no cell is alive
after `destroy`; the same comparison from a Rust crate with no dependency (an `extern "C"` block, `#[repr(C)]`
structs, the static library linked by `build.rs`, `cargo --offline` into a temporary target) and from Swift (the header
as a bridging header); a boxed `Result`, whose `Err` text is built at run time; the example called from C, Python and
Rust; a seeded random test feeding mutated and random bytes through the UTF-8 decoder and comparing with
.NET's strict decoder; the top-level code's failure and re-run; handles outliving their runtime; `nm` on the object
and the shared library; the header compiled as C++. `Tests/Froglet.Mcp.Tests/FrogBuildLibTests.cs` runs the real
`frog build --lib`: the files, a C program linked against the static and the shared library, two builds that are the
same bytes, `--static`/`--name`, a refusal, the usage error and the help. A test whose toolchain is missing (a C or
C++ compiler, cargo, swiftc, python3) skips, passing, and writes why to its output; every process it starts has a
timeout. Calling C, C++ and Rust libraries from Froglet, the other direction, is `extern`'s and tested apart.

## Not yet

- Nullable types (`T?`): a nullable handle could be `NULL`, a nullable scalar needs a flag; refused for now.
- Callbacks: a C function pointer passed where Froglet takes a function value.
- Reading a handle from C: a record handle's fields, a list's elements. Today a handle is passed back to Froglet.
- Enums with payloads as C tagged unions rather than handles.
- `Result<T, Error>` and `Int(Float)` are not native yet (the C backend's FLETC1501 and FLETC1502), so a library cannot
  use them.
- A `Float32` is a C `float` natively, where the VM computes it in double precision; a result can differ in its last
  bits (found by the native strings session, not specific to libraries).
- Windows builds are untested; a library is built for the host platform only.
