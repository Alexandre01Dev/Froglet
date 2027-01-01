# Froglet as a C library: `frog build --lib` and its ABI

`frog build --lib` compiles a Froglet module's exported functions through the native C backend into a C library
that Rust, C, C++, Go, Python or Swift can call: a static library, a shared library, and a public header. CCMEL, the
native runtime (`Froglet/Native/froglet-rt.h`), is compiled in; the library needs libc and libm and nothing else.

To use the library from Python, C#, Java, JavaScript, Go, Swift, Rust or C++, do not start here: `frog build --lib --for python` writes the package, and
[libraries.md](libraries.md) shows it. This page is what those packages, and a program in C, are written on.

This page is the contract. The decision is Part H of `LILYFRAME_PLAN.md` (§7d); the implementation is
`Froglet/Compilation/C/FletCLibrary.cs` (the mapping, the header, the wrappers), `Froglet/Native/froglet-rt-lib.h`
(the boundary inside the library) and `Tools/FrogCli/Cli.Build.cs` (the command). The frog written in Froglet keeps the same
contract through its LLVM back end (`Tools/FrogCliSelfHost/src/Cli/Lib*.flet`, `Tools/FletLlvm/runtime/fletllvm-lib.c`), and adds
[revision 1](#revision-1-threads-null-elements-functions-other-languages) to it. The example is `Examples/Froglet/c_library/`.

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
build/scoring.api.json    what it exports, for a tool that writes another language's side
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

`frog build --lib [file.flet] [--static | --shared] [--for <languages>] [-o <folder>] [--name <name>] [--cc <compiler>]`

- Without a file, the project's library module `<name>.flet` (the module `frog publish` checks).
- `--static` or `--shared` builds only that kind; both by default.
- `--for python,rust` or `--for all`: also the library as those languages expect one, each in a folder of its name
  ([libraries.md](libraries.md)). `--lib` may then be left out.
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

**On Windows with MinGW** — `gcc`, or `clang` for MinGW, whose `-dumpmachine` is `…-mingw32` or `…-windows-gnu` —
the DLL is linked with `-static`. Its imports are then the system's DLLs only, for example:

```text
words.dll imports  KERNEL32.dll, msvcrt.dll          (the UCRT's api-ms-win-crt-*.dll with a UCRT toolchain)
not                libgcc_s_seh-1.dll, libwinpthread-1.dll
```

Without `-static`, a module that uses a persistent collection imports `libgcc_s_seh-1.dll`, for the
`__popcountdi2` of the runtime's trie, and that DLL needs `libwinpthread-1.dll`. A host that looks for DLLs only
beside the library and in System32 fails to load it (Windows error 126): this was Scalpel v3's `scalpel.dll`. Only a machine with MinGW, or with
Git's mingw64, on PATH would hide the problem. The libraries the module's externs call stay dynamic. `frog run
--native` links its programs the same way, and so do the native libraries packages build from their sources. With
clang for MSVC nothing changes, because the MSVC runtime is the system's.

## What is exported

Every `export fun` of the module; every exported class and interface, with its constructors, methods, static methods
and public fields (see [Classes](#classes)); and every exported record and enum, declared in the header even when no
function uses it. A function that is not exported is compiled in if an export calls it, and is never visible. `export extern` declarations are C functions already and are
not wrapped. Every name is prefixed with the library's: `export fun score` is `scoring_score`, `record Jump` is
`scoring_Jump`, and its variant `Medal.Gold` is `scoring_Medal_Gold`. Froglet names are kept as written (`safeDiv`
stays `scoring_safeDiv`); a parameter named like a C keyword or one of the wrapper's own names (`runtime`, `result`)
gets a trailing `_`.

An exported overload set (FROGLET_SPEC.md §10) gives each overload its own symbol, with a readable suffix built from
its Froglet parameter types (`FletOverloadNames.ReadableIdentifier`): `export fun area(shape: Circle)` and
`export fun area(shape: Square)` become `geo_area_circle` and `geo_area_square`, and `area(width: Float, height:
Float)` becomes `geo_area_float_float`. A name declared once keeps its plain symbol. The header's comment above each
function shows its Froglet signature, so the C caller sees which overload a symbol is.

### Explicit symbols: `@symbol`

`@symbol("name")` before an `export fun`, a constructor or a method of an exported class gives it that C symbol instead
of the generated one — for an overload, or any name the C side prefers:

```flet
@symbol("geo_area_of_circle")
export fun area(radius: Float): Float { return radius * radius * 3.0; }
export fun area(width: Float, height: Float): Float { return width * height; }   // geo_area_float_float

export class Point {
    @symbol("geo_point_norm2")
    fun norm2(): Float { return this.x * this.x + this.y * this.y; }
}
```

It is a built-in annotation like `@allow`, spelled after `extern … as "symbol"`, its mirror for imports (`@export`
cannot be one: `export` is a keyword). The virtual machine and the IL tier ignore it. The name is used as written — it
need not carry the library's prefix, though a prefix keeps two libraries apart — and is checked when the library is
built: a C identifier of at most 128 characters, not a C keyword, not starting with `__`, `flet` or `froglet`, and no
other exported symbol, handle function or upcast may have it. Each refusal is FLETC1516 and names the line of the
`@symbol`: one without a single string argument, one before anything a library exports (a field, a private function),
two on one declaration, a name that is not valid, a collision.

Only the exported functions and class members, the handle types' `_retain`/`_release`, and the runtime's six functions
are visible (the upcasts are `static inline` in the header):
everything else, CCMEL included, is `static` in the library's one translation unit (`FROGLET_RT_PRIVATE`), so two
Froglet libraries in one process never share or clash over a pool, even linked statically. A test checks the symbol
tables with `nm`.

## The mapping

| Froglet | C parameter | C result (last parameter) |
|---|---|---|
| `Int` | `int64_t` | `int64_t *result` |
| `Float` | `double` | `double *result` |
| `Bool` | `bool` (`<stdbool.h>`) | `bool *result` |
| `Int8` … `Int64`, `UInt8` … `UInt64` | `int8_t` … `uint64_t`; one above 9223372036854775807 is `<LIB>_MISUSE`: Froglet holds none | the same, by pointer |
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

### Classes

An exported class or interface is a handle type, `<lib>_<Class>`, with `_retain` and `_release`, and each member is a
function of the library:

| Froglet | C |
|---|---|
| `init(x: Float, y: Float)` (or no `init` at all) | `geo_status geo_Point_new(geo_runtime *, double x, double y, geo_Point **result)` |
| `init polar(radius: Float, degrees: Float)` | `geo_status geo_Point_polar(geo_runtime *, double radius, double degrees, geo_Point **result)` |
| `fun scale(by: Float): Point` | `geo_status geo_Point_scale(geo_runtime *, geo_Point *self, double by, geo_Point **result)` |
| `static fun origin(): Point` | `geo_status geo_Point_origin(geo_runtime *, geo_Point **result)` |
| `var x: Float` | `geo_Point_get_x(geo_runtime *, geo_Point *self, double *result)` and `geo_Point_set_x(…, double value)` |
| `readonly label: String`, `const` | a getter only: `geo_Point_get_label(…, geo_string *result)` |
| `static var made: Int` | `geo_Point_get_made(geo_runtime *, int64_t *result)` and `geo_Point_set_made` |
| `private var secret` | nothing: a private field is not part of the class's surface |

A method takes its object first, as `self`. Overloaded constructors and methods carry the same readable suffix as
overloaded functions — `init(x: Float, y: Float)` beside `init(other: Point)` is `geo_Point_new_float_float` and
`geo_Point_new_point`, `scale(by: Float)` beside `scale(by: String)` is `geo_Point_scale_float` and
`geo_Point_scale_string` — and `@symbol` names any of them. A static method and a named constructor cannot share a
name: the compiler already refuses that. A class without `init` is still built with `<lib>_<Class>_new()`; an abstract
class or an interface has no constructor, only its methods, which a handle of any class implementing it is passed to.

Fields get functions because they are the class's public surface in Froglet: without them a C caller would need a
method per field. A setter is a Froglet assignment, so it keeps the field's contract — a `readonly` or `const` field
has no setter, and a value outside an exact-width field's range fails as it does on the VM. A method that changes
fields and the field functions see one object: two handles to it, or a handle and Froglet code, share it.

**Inheritance.** A subclass is its own handle type, and a handle of it is accepted wherever its base class or an
interface it implements is expected — the check is the class's own assignability, the same the VM makes. In C, where
the handle types are distinct, the header converts without a cast and without a count:

```c
static inline geo_Point *geo_Point3_as_Point(geo_Point3 *handle);   /* in geo.h, for every subclass and base */

geo_point_norm2(runtime, geo_Point3_as_Point(p3), &norm);           /* a Point3 where a Point is expected */
```

A subclass's own constructors, methods and fields are its functions (`geo_Point3_new`, `geo_Point3_volume`); what it
inherits is called through the base's (`geo_point_norm2` above), and overriding methods dispatch as in Froglet. The
reverse — a `Point` passed where a `Point3` is expected — is `<LIB>_MISUSE`.

**Under the hood.** Each member is called through a small Froglet function that `frog build --lib` generates and
compiles with the module (`FletCLibrary.CompileSource`; `FletCLibraryExports.Glue` is its text): `fun
__flet_c_7(x: Float, y: Float): Point { return Point(x, y); }`. To the mapping, the C backend and the virtual machine
a member is then an ordinary function, so it crosses by exactly the rules above and the tests compare each member's
answer with the VM calling the same function. The names starting with `__flet_c_` are kept for it.

### What is left out: FLETC1518

An exported top-level function whose signature cannot cross fails the build (FLETC1515). A class member that cannot —
a method taking an `Any`, a field of a function type, a generic or `async` method, a `ref` parameter, a field without
a declared type — is left out of its class instead, with a FLETC1518 warning that names it and says why, and the rest
of the library is built: Froglet methods cannot be made private, so failing would leave no way to export the class. An
exported `struct` (copied on every assignment, which a handle cannot be) and an exported variable (a global crosses
only through a function) are FLETC1518 too. `frog build --lib` prints each warning, and the header lists them:

```c
/*
 * Exported but not in this library (FLETC1518):
 * - Left out of the C library: The method 'Point.maybe(x: Any)' (line 30): parameter 'x' is 'Any', which has no C mapping: …
 */
```

Nothing exported is left out silently.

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
int32_t scoring_abi_version(void);   /* SCORING_ABI_VERSION: 2 */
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
  the top-level code again. Code that shares the library with code it does not know calls `runtime_shared` instead
  ([revision 1](#revision-1-threads-null-elements-functions-other-languages)).
- **One thread at a time**: CCMEL's counts are not atomic and its pools are not locked, as on the VM, where a runtime
  belongs to the thread that drains its scheduler. Any thread may call; since revision 1 the library itself makes the
  others wait, before it the caller had to.
- After every call, as when a native program's entry point returns, the cycles the call left are collected. A library made by the
  frog written in Froglet lets some calls go by when looking for them is long, in an object that holds very much.
- Untrusted code does not belong in a native library: it runs on the VM under an instruction budget, or in WASM
  (Part H). A library is code the embedding program trusts.

A library built with `-DFROGLET_TRACK_ALLOCATIONS` also exports `<lib>_debug_live_cells()`, the Froglet cells alive,
which is 0 once the runtime is destroyed; the tests use it.

### Memory (additive, still ABI 2)

Every library also exports its runtime's *world* ([memory.md](memory.md)): its heap (the C library's `malloc`, or one
mimalloc heap given back whole by `destroy` with `allocator = mimalloc` or `frog build --lib --malloc mimalloc`), its
counters and its limits. A library is on `malloc` unless asked, on Windows too ([memory.md](memory.md)).

```c
scoring_status scoring_runtime_create_with(scoring_runtime **runtime, const FrogletWorldConfig *config);
scoring_status scoring_memory_stats(const scoring_runtime *runtime, FrogletMemoryStats *stats);  /* stats->size first */
scoring_status scoring_memory_configure(scoring_runtime *runtime, const FrogletWorldConfig *config);
uint64_t scoring_memory_collect(scoring_runtime *runtime, uint64_t budget_ns);   /* 0: all; returns candidates waiting */
uint64_t scoring_memory_trim(scoring_runtime *runtime, uint64_t max_bytes);       /* 0: all; returns bytes given back */
scoring_status scoring_memory_on_pressure(scoring_runtime *runtime,
    void (*handler)(void *context, uint64_t bytes, uint64_t quota), void *context);
```

`create` is `create_with(runtime, NULL)`. The two structs are in the header, versioned by their `size` field: a host
built against an older header passes a smaller size and gets the fields it knows. Reading the stats costs a copy of a
dozen counters, cheap enough for every frame. The cycles a call leaves are collected as it returns, by default whole; a
library that keeps much lets them wait until they are worth the walk, and never holds more for that than a quarter of
itself and 1 MiB ([memory.md](memory.md), "The collector"), so call `scoring_memory_collect(runtime, 0)` once the
library rests. A world configured with `gc_budget_ns` collects for at most that long and leaves the rest to the next return or to
`scoring_memory_collect`. `gc_idle_only` skips this end-of-call collection. The candidate threshold can
still trigger collection during a call. Trimming, pressure handling and destruction can also do work.

The world has one pressure handler. Setting it through any runtime replaces the previous handler.
Keep its context valid until registration ends and all calls to the handler have returned. Pass
`NULL` to unregister it before freeing the context. Destroying a private runtime removes the
handler when the library shuts down. Once a shared runtime joins, destroying a view leaves the
world and its handler in place. A pressure handler can destroy the last private runtime and
create a new one. Handles from the old world, including any returned by the call just ending,
are then invalid.

The self-hosted compiler accepts `frog build --lib --gc auto` (the default) and `--gc reference`.
The former can replace a closed graph in a straight-line integer function with its scalar values.
It checks the argument tag and the active memory domain on each call. If allocation may fail under
a quota or failure injection, it creates the original cells in order and keeps their links in the
compiler's field model. Each cell has one owner on both success and failure. With no limits,
allocations and peak bytes can decrease, including when pooling is disabled. `reference` retains
the original graph operations. Neither option certifies the whole library. `--gc static` is
unavailable for libraries.

For a single-threaded library whose only list elements are numbers, booleans, text or null,
`auto` checks the whole module, including the C handle operations. When all writers are known
and slices can only copy those elements, reference counts determine when to drop the contents.
The adapter can keep an empty block charged until its usual return to the allocator. This
preserves the host's allocation limits and pool reuse without tracing the list. A time budget
limits work in slices of 256 entries; the number of slices completed depends on the clock.
The collection and collector-storage counters can differ from `reference`.

## Revision 1: threads, null, elements, functions, other languages

Everything above still holds: a program written for ABI 2 compiles against the new header and runs against the new library
unchanged, and `<lib>_abi_version()` is still 2. What is new has a number of its own, `<lib>_abi_revision()`, 1 (0 is a library
that has no such function). The frog written in Froglet makes these libraries.

### Any thread, any time

- **A call from any thread.** One goes in at a time; the others wait. A thread that is in the library may call it again.
- **Retain and release from any thread, without waiting**: a collector's thread or a finalizer may release while another
  thread is in a call. The last release only notes that nobody holds the object; the next call that begins or ends lets it go.
- **What you hold is a number written as a pointer**, for handles and runtimes both. It is never an address: do not read it. A
  released handle, a handle of another library, of a runtime that is gone, or a number out of nowhere is told from a live one
  and gives `<LIB>_MISUSE`, instead of undefined behaviour. It has 47 bits, so a language whose numbers are doubles keeps it whole.

### One library for the whole process

```c
scoring_status scoring_runtime_shared(scoring_runtime **runtime);
```

Two parts of a program that do not know each other cannot agree on who calls `create`. With `shared` each gets a runtime of its
own, which holds the errors of its own calls, on the one library of the process: the first call starts it, and it stays until
the process ends. A call and the reading of its error are then one step for each thread that has a runtime. `destroy` lets go of
the runtime it is given and of nothing else. Handles belong to the library, not to a runtime: one made through a runtime is used
through any other.

A program that called `create` keeps the library to itself as before; a `shared` that comes while it runs joins it.

### What may be null

| Froglet | C parameter | C result |
|---|---|---|
| `Int?`, `Float?`, `Bool?`..., an enum or a record of numbers and `?` | `const int64_t *n`: `NULL` is null | `bool *has_result, int64_t *result` |
| `String?` | `NULL`, with a length of 0 | `utf8` is `NULL` |
| `Counter?`, `List<Int>?`, any other | `NULL` | `NULL` |

A plain `String` still takes `NULL` with a length of 0 for `""`, and a plain `Counter` still refuses `NULL`.

### Lists, maps, sets, records and enums, one element at a time

What is a handle for C is now read and made there. Each type that an export uses has its functions, with the status, the runtime
and the result as everywhere:

| Type | Functions, after `<lib>_<Type>` |
|---|---|
| `List<Int>`: `scoring_List_Int` | `_new`, `_count`, `_get(index)`, `_set(index, value)`, `_add(value)` |
| `Map<String, Int>`: `scoring_Map_String_Int` | `_new`, `_count`, `_key_at(index)`, `_value_at(index)`, `_has(key)`, `_get(key)`, `_set(key, value)` |
| `Set<String>`: `scoring_Set_String` | `_new`, `_count`, `_at(index)`, `_has(value)`, `_add(value)` |
| a record that is a handle | `_new(every field)`, `_get_<field>` |
| an enum that holds something | `_new_<Variant>(what it holds)`, `_variant` (its number), `_get_<Variant>_value` (or `_value1`, `_value2`) |

An index out of the list, a key that is not there or the value of another variant is an error with its code, as in Froglet.
`<lib>_object_type(handle)` says which class an object given as its base class or an interface was made of
(`scoring_Card_type`...). `<lib>_object_identity(handle)` says which object it is: the same number for two handles of one object,
and for no others, while they are held. A language that has one object of its own for each finds it again by that.

### Functions given to the library

A parameter `say: fun(String, Int): Int` takes a function of the caller's:

```c
typedef struct scoring_function {
    int32_t (*call)(void *context, const char *arguments, size_t length, scoring_string *result);
    void *context;
    void (*release)(void *context);
} scoring_function;

int32_t scoring_string_set(scoring_string *string, const char *bytes, size_t length);
```

- The library calls `call` with the arguments [as bytes](#values-as-bytes), one after the other. What the function gives goes in
  `result`, as bytes too, by `scoring_string_set`; nothing, for a function that gives nothing. It returns 0.
- **It fails** by putting two texts there, a code and a message, and returning anything else. In Froglet that is an `Error`, which
  a `catch` may stop; else the call that led there ends with the same code and message.
- **`release` is called once**, whatever happens: when the library holds the function no more, or when the call it was given to
  refuses its arguments. It may call the library. It may be `NULL`.
- The function runs on the thread that called the library. If the library kept it (a class that remembers it), on the thread of
  the call that uses it. It may call the library.
- An object among the arguments is given: release it. An object in the answer is lent: it must live until the next call.

A function crosses as a parameter only, of 16 parameters at most; not in a list or a record, and none is given back.

```c
static int32_t count(void *total, const char *arguments, size_t length, scoring_string *result) {
    int64_t points;                                   /* fun(Int): Void */
    memcpy(&points, arguments, sizeof points);
    *(int64_t *)total += points;
    return 0;
}
```

### For other languages: numbers and pointers only

A record by value, and one call for each element, are what other languages do worst. Each function that takes or gives a record, a
list, a map, a set, what may be null or an enum that holds something has a second one, named with `_p`, for them:

```c
scoring_status scoring_best_p(scoring_runtime *runtime, const scoring_Jump *first, const scoring_Jump *second, scoring_Jump *result);
team_status team_total_p(team_runtime *runtime, const char *numbers, size_t numbers_length, int64_t *result);
```

A record of numbers is given and written by pointer. Everything else is **bytes**: as a parameter, a pointer and a count, read
before the call returns; as a result, a `<lib>_string`, freed by `<lib>_string_free`.

#### Values as bytes

One after the other, nothing between, little-endian:

| Type | Bytes |
|---|---|
| `Bool` | one, 0 or 1 |
| `Int`, every other whole number | eight, signed |
| `Float`, `Float32` | eight, a `double` |
| `String` | the count of its UTF-8 bytes in eight, then they |
| `T?` | one byte, 0 for null; or 1, then the value |
| `List<T>`, `Set<T>` | the count in eight, then each value |
| `List<UInt8>` | the count in eight, then the bytes themselves |
| `Map<K, V>` | the count in eight, then each key followed by its value |
| a record | its fields in their order; one that has none, a byte, 0 |
| an enum | its variant's number in eight, then what the variant holds |
| a class, an interface, or either and `?` | the handle in eight, 0 for null, without the byte before. A parameter lends it; a result gives it, to be released |

Each byte is checked: a count that goes past the end, a byte left over, a flag that is neither 0 nor 1, a number outside its type,
a variant that does not exist, text that is not UTF-8, a handle nobody holds, or more than 200 values one inside the other is
`<LIB>_MISUSE` with a message that says which. The most there may be is 2^31 - 1 bytes.

### A module that uses other languages, or workers

A module may import C and Rust files and declare an `extern`: they are compiled into the library, which shows none of their
functions. A module that starts workers ([std.parallel](../../Bundled/std.parallel/README.md)) runs in a thread that belongs to
the library: the caller's thread waits for the answer.

For a private runtime, call `runtime_destroy` from a host thread before unloading the library.
The last host call waits for the library thread and its workers. Shutdown wakes pending worker
timers and channel waits. Foreign calls and synchronous computations must return on their own.
A loop that catches a refused wait and retries forever will also keep `runtime_destroy` waiting.
Do not unload while other host calls or callbacks are still running, or while any foreign code
can still call a function in the library. A `runtime_shared` world lasts for the process.

#### Retained callbacks

When imported C code keeps a Froglet function, the function belongs to the runtime or worker
that gave it. Shutdown revokes all its retained callbacks before it releases the first capture.
This also applies when a destructor calls another callback, and when C has kept an old pointer
across a restart. While the library remains loaded, a revoked callback returns zero for a
scalar result or returns immediately for `void`. It never enters the next runtime.
An expired **borrowed** callback still stops the program with `FLET3108`.

Call live functions on the thread that registered them. In a library without workers,
a retained C callback can also enter from another thread when the library is idle.
If the library is busy, an unexpected thread gets `FLET3108` instead of waiting for an
operation that might itself be waiting for that thread. With workers, the registering
thread belongs to the library. Stop foreign callers before unloading the library, including
any `atexit` handlers. No function address is valid after unloading.

Use a `void *user` context when possible. Without one, a callback parameter has 64 function
addresses for the entire time the library is loaded. An address already passed to C cannot be
given to a different callback, even after shutdown: C might still hold the old pointer.
The next distinct registration fails with `FLET2005` when those addresses are exhausted.

An `extern` running on a child worker must not wait for a call into its parent library. The
parent may be waiting for that very child. Exported calls from that worker to its own library
return `MISUSE`. Destroying the runtime there invalidates its number immediately and defers
cleanup. The host can call `runtime_destroy` again with that number to wait for shutdown,
even if the worker issued its request between host calls. A destroy during a foreign destructor
also waits until the enclosing release finishes before freeing the world. During startup and
shutdown, attempts to create or share a runtime return `MISUSE`. A pressure callback runs
at a safe point and can destroy a private runtime and create another one.

`build/src/` then has not everything: build such a library with frog on the other system. By hand, `fletllvm-lib.c` needs
`-DFROGLET_RT_WORKERS=1` for a module that starts workers.

## Pages (ABI 2)

ABI 2 adds what a page script needs ([dom.md](dom.md)); a library that does not include std.dom exports nothing more,
its only change being the version. A library whose logic includes std.dom (or std.json, or calls std.trace) also
exports:

```c
logic_status logic_dom_attach(logic_runtime *runtime, FrogletDomHostFn host, void *context);
logic_status logic_dom_dispatch(logic_runtime *runtime, int64_t listener, int64_t event);
logic_status logic_dom_message(logic_runtime *runtime, int64_t listener, const char *channel, size_t channel_length,
                               const char *payload, size_t payload_length);
logic_status logic_dom_forget(logic_runtime *runtime, int64_t listener);
```

`FrogletDomCall`, `FrogletDomResult` and `FrogletDomHostFn` are in the header (guarded by `FROGLET_DOM_TYPES`, so that
two libraries' headers can be included together). The host attaches its function before `start`. The document
handle must remain stable during one export, event or message callback. Within that call the native library
reuses the first successful, positive `document` handle (op 1). The next invocation asks again. The host still
receives every element creation and every property read or write.

The call carries `op` naming the member (DomApi.cs), `node` the receiver's handle, `text` and
`text2` the String arguments (UTF-8, the library's until the host returns), `other` then `number` the node, listener and
Int arguments, a Bool always in `number` (0, 1; -1 when an optional one is left out). The host answers `status` 0, 1
(refused: FLET3305), 2 (no such node: FLET3304) or 3 (a bound: FLET3306), with the reason in `text`; `value` for an
Int, a Bool or a node (0: null); `text` with `has_text` for a String (the host's until it is called again); `nodes` for
a list of elements.

Handles are the host's numbers: a page value is a `FROGLET_HANDLE` (kind 12, the type's tag in the auxiliary byte),
not counted, never dereferenced by the library. The script's listeners and callbacks are kept in a table on the
library's side (65,536 functions at a time); the host is handed their 1-based index (`addEventListener`,
`setTimeout`, `onMessage`) and calls `dom_dispatch(listener, event)` (the event's handle, 0 for a timer) or
`dom_message(listener, channel, payload)`. Once nothing the host keeps names an index (a timer that ran or was
cleared, a listener removed, its node let go), the host calls `dom_forget(listener)` between two calls: the function is
released and the index may be handed again for another, so the table holds the live timers and listeners, not every
function ever given (a script that sets a timer at each gesture reached the bound after some 8,000 pane moves, and kept
every closure until then). A host that never forgets keeps them until `runtime_destroy`, as before. A listener
that fails returns `<LIB>_FAILED` with the error, which the host reports and goes on, as a browser reports a
listener's exception. std.json's documents are freed when the call from the host returns (FLET3302 for a value kept
longer).

**What waits.** A page has its host's loop, and none of its own. After each `dom_dispatch`, `dom_message` or
export, the library runs what an `await` left ready; it never waits. `dom_attach` and `dom_forget` run nothing. For a `sleep()` it asks for one timer, the earliest: `op` 2
with `other` from 65537 to 66560, a listener that is no function of the script's, taken back by `op` 4 when an earlier one is
needed. The host treats it as any other: `dom_dispatch(other, 0)` when it is due, then `dom_forget(other)`. A sleep
that began in a call ends in a later one, `sleep(0ms)` too, so the host draws in between. A failure that nothing awaits is the
error of the call after which no sleep is left (`FLET2032`). The top-level code of a page does not wait either: what it left goes on
after the host's first call. A page that starts workers is asked again every 15 ms while it waits for one. A library without
std.dom runs its Futures as it starts, and not after a call.

std.trace reaches the engine's black box through the same function: `trace.mark(name, detail)` is `op` 180 (`text`
the name, `text2` the detail, absent when the call gave none), a measure's begin 181 (`text` the name) and its end 182
(nothing else), `trace.report(reason)` 183 (`text` the reason; `value` non-zero when a report is being written). The
end of `trace.measure(name, fun() { … })` is sent on every way out of the block: its end, an early `return`, a
failure, whether it stops the call or is caught around the measure. Tracing never fails a script: without a host, or
when the host answers a non-zero `status` (one older than the black box), a call does nothing and `report` is
false; nothing is sent for a measure nested deeper than 64, and an end only for a begin the host accepted. LilyFrame's
host cuts names to 120 bytes and details to 1000, and ends the measures still open when a call into the logic returns.
`trace.plot` and `trace.frame` have no operation yet: in a library they do nothing (a profiler's only, see
[tracy.md](tracy.md)); when the black box takes them, they will be the next free operations, added by the session
that owns the page ABI.

std.dom's history is `op` 200 (the global `history`) and 201 (`location`), then History's `pushState` 202 and
`replaceState` 203 (`text` the state, `text2` the address), `back` 204, `length` 205, `state` 206 (`has_text` false for
null), Location's `pathname` 207, `search` 208, `hash` 209, `href` 210, Event's `state` 211, Location's `hash` set
212 (`text` the fragment), Event's `oldURL` 213 and `newURL` 214 (a hashchange's addresses, "" for another event)
(DomApi.OpHistory).
LilyFrame's host answers them (dom.rs: steps bounded, another origin refused); a host without a history answers
them with a refusal; the web build calls the browser's.

std.system reads the machine through it too: every verb is `op` 190 (`text` the verb, `text2` its argument), its
answer the result's text, JSON that the module decodes ([system.md](system.md)). A non-zero `status` is a refusal:
the call fails with FLET3006 and the result's text as its message (cut to 480 bytes at a character's start), or a
message of the runtime's when the host gave none; without a host the call fails the same way. `system.available()`
asks the verb `available` and is false on any refusal. LilyFrame's host answers only a page its user granted
`system`.

std.project, the line of frog's project window to frog, is `op` 191 the same way (`text` the verb, `text2` its
argument, the answer JSON; [project.md](project.md)). LilyFrame's host answers only an app granted `project` with the
frog executable to run, and runs only that executable with a fixed list of invocations.

std.unbound, Scalpel's line to unbound-electron, is `op` 192 the same way (`text` the verb, `text2` its argument, the
answer JSON text the program decodes itself). LilyFrame's host answers only an app granted `unbound` with the
unbound-electron launcher to run.

std.webgl reaches the host's WebGL 2 through it: `op` 220 is a call (`text` its bytes: the context, the method's number, then
each argument with its tag; `text2` the bytes of an array it sends), 221 a method's number (`text` its name; -1 for none), 222 a
frame asked for (`other` the listener; `value` the timer, which `op` 4 cancels), 223 an element watched (`node`; `number` 0 on
the screen, 1 its size in pixels, 2 its content), 224 a file of the page's site (`text` its address, `number` the most bytes),
225 a picture decoded (`text2` its bytes). When the host dispatches one of these listeners, the library asks what it is told: 227
a frame's time, 226 anything else. Their listeners are numbered from 66561, after those of std.dom and of its timers, and are let go by
`dom_forget` as the others. The answer to 220, 226 and 227 is in the result's text, written as an argument is. LilyFrame's
`native/lilyframe-host/src/froglet/dom/webgl.rs` says both byte by byte; a host without WebGL answers null to `webgl2`, or a
refusal.

LilyFrame's host (`native/lilyframe-host/src/froglet/dom.rs`) implements the function on its copy of the page,
checks every call as the web build does, and turns the changes into the page's mutation records.

## Refusals: FLETC1515 and FLETC1516

A signature that cannot cross is refused when the library is built, never discovered at run time. Each refusal names
the function, its line and the parameter, and every one is reported, not only the first:

```text
error: 'maybe.flet' cannot be built as a C library
  [FLETC1515] The exported function 'pick' (line 4): parameter 'value' is 'Any', which has no C mapping: scalars, String,
  records, enums, classes, lists, maps and sets cross the C ABI (Docs/froglet/c-abi.md); Any and other types do not.
  → frog explain FLETC1515 says why; Docs/froglet/c-abi.md lists what crosses the C ABI.
```

FLETC1515: `Any`, a function given back or held by a list or a record (as a parameter, one crosses since
[revision 1](#functions-given-to-the-library)), a nullable type (`Int?`, `Point?`; only before
[revision 1](#what-may-be-null)), a parameter without a declared type, a `ref`
parameter, a generic or `async` function, a `struct` (copied on assignment, which a handle cannot be), a `Result`
parameter. FLETC1516: a module that exports nothing, a library name that is not a C identifier, two names that would
be one C symbol (a function `runtime_create`, a method `release`, say), a wrong `@symbol`. A class member that cannot
cross is FLETC1518, a warning ([above](#what-is-left-out-fletc1518)). A function the C backend itself cannot compile is refused with
the backend's own FLETC15xx, the same `frog run --native` reports. `frog explain FLETC1515` describes each.

**The frog written in Froglet** warns with FLETC1502 of what its runtime does not have, in a library as in a program:

```text
warning FLETC1502: A native program has no std.gpu.device: it stops when it comes to this.
  --> library.flet:12:12
```

A warning, because the program runs as long as it does not come to it. The build looks at what can run: the top-level code and what that reaches, and for a library what its exported functions
reach. A function nobody calls may name a page's functions. Its runtime has `std`, `std.math`, `std.json`, `std.fs`,
`std.process`, `std.env`, `std.cli`, `std.memory`, `std.platform`, workers, and `std.trace`, which does nothing;
`std.system`, `std.project` and `std.unbound` answer that no host is there. A program has `std.http` too; in a library
`listen` fails (FLET3201), since nothing there would answer a request. It has no `std.dom` and no `std.webgl`. A library
whose code asks a page has `std.dom` too, and the four above
ask its host: see the next section.

## A page as a library, with the frog written in Froglet

```sh
frog build --lib src/window.fletx --shared      # an application: a file that exports App
```

makes the library, and the page that uses it:

- With `--dev`, a save compiles only what it changed: 0.6 s against 1.2 s for an application of 5,000 lines, on a Mac with
  Apple's processor. `src/` then holds the C wrappers, without the module's IR: build without `--dev` for another platform.
  For the library you give to others, `--release`: clang then makes it on that Mac too, in 13 s, and it runs faster.
- A library whose exported code reaches `std.dom`, `std.trace`, `std.system`, `std.project` or `std.unbound` exports the
  four functions of [Pages](#pages-abi-2). (The C# frog also counts `std.json`.) Every other library is what it was,
  byte for byte.
- When its exports take and give numbers, truth values and texts only, as `start` does, the compiler follows what the
  application's values can be from there, as it does in a program: half the code. (Not with `--dev`, which builds
  sooner without.) Lists, records, objects and functions that C holds can be changed or read from outside, and nothing
  is then supposed of them. `FROG_CHECK_KINDS=1` has the library check each value that it takes for granted.
- `App` stays in Froglet: it gives a `Node`, which is not a C type. When the file has no `start` of its own, the build
  adds one that puts `App()` in the body.
- `window.native.fletx`, when it is there, is what is built; the page is still the one of `window.fletx`.
- The page is `window.html`, with the templates, the style sheets beside it and `<script type="application/froglet"
  src="window.fletx">`. It goes to the project's site folder (`site = "dist"` in `project.pad`), else beside the file.
  Each `.moss` file gives its `.css` there. A page you wrote keeps its text and gets the templates only; `--page
  page.html` names another one.
- With a site folder, the library goes to `<site>/.lily/froglet`, where LilyFrame's host looks for it.
  The files of the project's public folder (`public = "public"`) go to the site as they are, except what is hidden (a
  name that starts with a dot, `.well-known` apart) and what a link takes from outside that folder; the build names what
  it leaves out. More than 32 folders one in the other are refused. Both folders are inside the project: anything else
  is `FLET1526`. **On Windows links are not looked for**: the site is given what one leads to, and the build says so
  (this path was tried on macOS only, never on Windows). Elsewhere `/usr/bin/perl` says where a link leads: without it, a
  public folder that holds links is refused, and one that holds none is copied.
- `project.pad` gives the title and the colors in `app { … }` blocks: `title`, `theme-color`, `theme-color-dark`,
  `window-radius`, `window-border` and its variants (`app title "…"` is the older line format's, FROGLET_SPEC.md §15.1).

What the four functions are given is checked: a runtime of another library, a listener the library never handed or let
go, text that is not UTF-8 or has no address, an event given to a listener that takes a message. Each gives
`<LIB>_MISUSE` or `<LIB>_FAILED` with a message, and the page goes on. While the host answers a call it may not come
back into the library: that is `<LIB>_MISUSE` too. `runtime_destroy` may be called there, when a page closes its window for
one. The host is not called again, so it may free what it gave as its context at once; what the page still asks in that call
fails with `FLET3301`, the call ends, and the runtime with it: any other call is then `<LIB>_MISUSE`, and another runtime
may be created. (A runtime that is shared keeps its page: it is its last view that ends it.)

Only files are built this way. A page of the network (`flet://`) is bytecode, run by FletVm's page runner
([tiered-loading.md](tiered-loading.md)); it never becomes native code. What a host may ask of that runner for a
stranger's bytecode (limits, a sandbox, two at once): [embed-machine.md](embed-machine.md).

`std.webgl` works in such a page as in a browser, but for `lessMotion`, which answers false. Not yet: Linux and Windows, where it was not tried.
`Tools/FrogCliSelfHost/tests/PageLibrary.sh` tests all of this.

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
(`cc -std=c11 -O2 -fvisibility=hidden -fPIC -c scoring.c`). On Windows the DLL exports with `__declspec(dllexport)`;
the header declares no `dllimport`, so a caller links the DLL, the static library or the `.c` itself with the same
header (`<LIB>_STATIC` is still accepted). MinGW gcc builds and runs the library tests on Windows.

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
after `destroy`; the class shapes — every constructor, overloads, statics, getters and setters, a subclass through its
upcast, an interface, retain and release, misuse — from C under the sanitizers and from Swift, each against the VM
calling the same glue function; every `@symbol` refusal and FLETC1518 warning; the same comparison from a Rust crate with no dependency (an `extern "C"` block, `#[repr(C)]`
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

- A function that Froglet gives back, and a function in a list or a record.
- Exported variables (FLETC1518 today): a getter and a setter per global would follow the field rule.
- A subclass's inherited members have no functions of their own; they are called through the base class's, which must
  then be exported by the same module.
- `Result<T, Error>` and `Int(Float)` are not native yet (the C backend's FLETC1501 and FLETC1502), so a library cannot
  use them.
- A function value's parameter of a map type whose values are held as dynamic values (`Map<String, fun(): Node>`,
  `Map<String, Any>`) is FLETC1501: the call through an unknown function value checks its arguments against their
  contracts, and the C backend checks a typed map by its native layout. A map of that kind is laid out
  `flet_map_text_any`, but the virtual machine's check looks at the kind alone, so it also takes a gradual `Map` (laid
  out `flet_map_any_any`) holding anything; a layout check would refuse what the virtual machine takes. A named
  function's parameter of the same type works. Pass the map to a named function, or hold it in a record.
- A List literal whose type comes from its context only, not from a declaration (`names([first, second])` with
  records), is a `List<Any>` natively, and reading it as the typed collection is FLETC1510. Declare it first:
  `List<Name> all = [first, second];`. A map, literal or `Map<K, V>()`, handed straight to a typed field
  (`this.counts = Map<Int, Int>()`), parameter, record field or result (`return {"a": 1};`) is built in that one's
  layout, as a checked declaration's is; held first anywhere else (an untyped `var`), or handed to a `Map<K, V>?`, it
  is a `Map`, and reading it as the typed map is FLETC1512.
- A `Float32` is a C `float` natively, where the VM computes it in double precision; a result can differ in its last
  bits (found by the native strings session, not specific to libraries).
- Windows builds are untested; a library is built for the host platform only.
