# Who owns what across `extern`

Froglet calls C, C++, Rust and anything else that exports C symbols through `extern` (FROGLET_SPEC.md §14.6). The
three tiers — the virtual machine, the typed IL tier and native C (CCMEL) — make the same call to the same symbol,
and they agree on one set of rules about memory: who allocates each value that crosses, who frees it, and how long
a pointer stays valid. This page is those rules. Each one is checked on all three tiers by
`Tests/Froglet.Tests/ForeignLibraryTests.cs`; the native runs are under AddressSanitizer and
UndefinedBehaviorSanitizer and must end with no live Froglet cell. The native programs of the self-hosted `frog` keep
the same rules, checked by `Tools/FrogCliSelfHost/tests/Extern.sh`. They look a library up at the first call, as the VM
does, and leave `errno` (and `GetLastError`) as the function left it, for the extern that reads it next.

One thing costs more there: they hold a list's elements as whole values, so every call copies the list to its C width
and back, where the other tiers lend its own array when it has that width already. A call lending 64 KB of bytes takes
some 60 µs on an Apple M-series processor, against 2 to 4 µs on the VM: read into a buffer of the size you expect, not
of the largest. A list given to two parameters of one call is still one array for the library, so an in-place cipher
(`seal(ref bytes, bytes, key)`) works as it does with the list's own.

## The rules, by kind of value

| What crosses | C type | Allocated by | Freed by | Valid for |
|---|---|---|---|---|
| a number or `Bool` argument | `int32_t`, `double`, `bool`, … | — (by value) | — | — |
| a `String` argument | `const char *`, NUL-terminated UTF-8 | Froglet, a copy | Froglet, when the call returns | the call |
| a `String?` argument | the same, or `NULL` for `null` | Froglet | Froglet | the call |
| a `List<T>` argument | `T *` then `size_t` | Froglet's own storage | never by the library | the call |
| a `ref` list (`ref bytes: List<UInt8>`) | `T *`, no count | Froglet's own storage | never by the library | the call |
| a `ref` scalar or `Pointer` (`ref n: Int`) | `int64_t *`, `void **`, … | Froglet, a cell or the variable | Froglet | the call |
| a record argument or result | the struct of its fields, by value | — | — | — |
| a `String` result, borrowed | `const char *` | the library | the library | until Froglet copies it, at once |
| a `String` result with `free "release"` | `char *` | the library | Froglet, through `release(ptr)`, once | until that call |
| a `Pointer` result | `void *` | the library | the program, through the library's own function | until it is released |
| a handle result (`handle H close release`) | `T *` | the library | the handle's `dispose()`, through `release(ptr)`, once | until `dispose()` |
| a handle argument | `T *` | — (the handle's own pointer) | never by the library | until `dispose()` |

The short version: **Froglet never frees what the library allocated, except a string it was told to release with
`free`; the library never frees, keeps or resizes what Froglet lent it.** A pointer Froglet lends — a string's
bytes, a list's elements, a `ref` cell — is valid only until the call returns.

## Strings

- A `String` goes in as a fresh UTF-8 copy ending in a zero byte. A lone UTF-16 surrogate becomes U+FFFD (the bytes
  `EF BF BD`), as .NET and the native runtime both encode it. The copy is freed when the call returns — natively,
  before any status check can leave the function, so no error path leaks it.
- **U+0000 is refused** (`FLET2005`): a C string ends at its first zero byte, so the library would read a shorter
  string than the program wrote. Pass bytes as a `List<UInt8>` when zeros are data.
- A `String` result is decoded **at once** into a new Froglet String, so a library's pointer is never held past the
  call: `sqlite3_column_text`'s buffer can be reused by the next step without the program noticing. Ill-formed
  UTF-8 becomes one U+FFFD per maximal subpart — the rule of .NET's `Encoding.UTF8`, the Unicode standard and the
  WHATWG decoder — and the native decoder is checked against .NET's on 4 000 seeded random inputs.
- **Pointer and length.** A function that takes `(const char *text, size_t length)` gets the copy and its byte
  length: `text.utf8Length` is the length of the very copy the call receives, a lone surrogate counted as the three
  bytes of U+FFFD (`Examples/Froglet/interop/rust/frogrs.flet`).
- **Bytes.** `toUtf8(text)` gives those bytes as a `List<UInt8>` — U+0000 included, as a zero byte — and
  `fromUtf8(bytes)` decodes bytes a library wrote into a String with the same U+FFFD rule as a String result
  (`Examples/Froglet/interop/zlib/zlib.flet`). A buffer is sized with `bytes.resize(n, 0)` before the call and cut to
  what the library wrote with `bytes.truncate(written)` after it.
- **Owned results.** `extern "lib" fun f(...): String free "release"` says the library allocated the string and the
  caller owns it. Each tier copies it, then calls `void release(void *)` from the same library with the pointer,
  exactly once; a `NULL` result is never passed to it. The release function is resolved with the extern, so a
  missing one is `FLET3103` before anything runs. Typical pairs: libc's `strdup`/`free`, curl's
  `curl_easy_escape`/`curl_free`, a Rust `CString::into_raw`/`from_raw`, a C++ shim's `malloc`'d copy/`free`.

## Pointers and handles

`Pointer` is an opaque `void *` only a native function produces. It has no literal, constructor, member or
arithmetic; `Pointer p = 5`, `Int a = p` and `p + 1` are compile errors. It can be compared, stored in a variable,
a field or a collection, and handed back to the library. At runtime it is erased to its address as an `Int`, as a
newtype is to its underlying type.

- A `Pointer` result that is `NULL` is `FLET3105`; declare `Pointer?` when the library may return none.
- **Prefer a handle.** In an extern block, `handle Connection close sqlite3_close_v2` declares the owner a facade
  used to write by hand: a `Disposable` class holding the pointer, private to it. Every extern of the same library
  takes and returns `Connection` instead of `Pointer`; `dispose()` calls `sqlite3_close_v2` once and forgets the
  pointer, so a second `dispose()` and `using` after an explicit `dispose()` do nothing; and passing a disposed
  handle to the library is `FLET3107` before the call, on every tier — not a dangling pointer inside the library.
  One library's handle cannot be passed where another's, or a `Pointer`, is expected (`FLET1860` across libraries, a
  type error between two handles), and NULL follows the `Pointer`/`Pointer?` rules (`H` result: `FLET3105`; `H?`:
  `null`).
- **A handle result is a new owner.** Each `H` result is a new handle that will release the pointer, so declare a
  function that returns a pointer it does not hand over — `memset`'s argument, `sqlite3_db_handle`'s connection — as
  returning `Pointer` (or don't declare its result). Two handles holding one pointer release it twice.
- With a hand-written facade over `Pointer`, the handle has one owner, the facade object that wraps it: it releases
  it in `dispose()` and sets the field to `null`, so a second `dispose` does nothing.
- Never free a pointer with another library's allocator, and never use a `Pointer` after its release: Froglet
  cannot see inside the library, so a dangling `Pointer` is undefined behaviour in the library, not a Froglet error.
  A handle closes that gap for the pointers it owns.

## Out-parameters (`ref`)

A `ref` parameter is one C pointer to the argument's storage. For a scalar the native tier passes the variable's
own address (its type is the parameter's, since refs are invariant); the VM and IL pass a cell holding the value.
Either way, what the library wrote is what the variable holds once the call returns. `ref p: Pointer?` is the
`sqlite3 **ppDb` of `sqlite3_open_v2`; `ref n: CULong` is zlib's `uLongf *destLen`. `ref database: Connection`, a
handle, is the same `sqlite3 **`: the call is given the handle (`sqlite3_open_v2(path, connection, flags, null)`),
its pointer is passed by address, and the handle owns what the library writes there — even on failure, when SQLite
may still return a connection, which `dispose()` then closes. What the handle held before is replaced, as in C, so
pass one that holds nothing (`Connection()`). A `UInt64` written back above
`Int64.MaxValue` is `FLET2003`, a `NULL` left in a `ref Pointer` is `FLET3105`.

`ref bytes: List<UInt8>` is the list's elements **without** their count, for the functions that take the count
elsewhere (`compress2(dest, &destLen, source, sourceLen, level)`). The library may write the elements; it must not
write past `bytes.length`.

## Errors from the other side

Native code runs outside every guarantee Froglet makes. Two things from other languages must never cross:

- **A C++ exception** unwinding through a C frame is undefined behaviour. Every `extern "C"` function of a shim
  catches everything (`catch (...)`) and turns it into a return code or `NULL`, with the message kept for the
  caller (`wordbag_last_error`). `Examples/Froglet/interop/cpp/wordbag.cpp` is the pattern.
- **A Rust panic** unwinding out of an `extern "C"` function aborts the process (or is undefined behaviour before
  Rust 1.81). Wrap the body in `std::panic::catch_unwind` and return an error code; keep `panic = "unwind"` in the
  release profile so there is something to catch. `Examples/Froglet/interop/rust/src/lib.rs` does it.

The facade turns those codes into Froglet's own errors — a `Result.Err` with the library's message, or a thrown
`Error` for a programming mistake such as a bad compression level.

## What `extern` cannot express yet

Each of these is a precise follow-up, not a workaround waiting to happen:

- **Callbacks.** A Froglet function as a C function pointer (`sqlite3_exec`'s row callback, `qsort`'s comparator,
  curl's write callback) needs a generated trampoline per signature — `UnmanagedCallersOnly` on the VM and IL, a C
  function natively — and an owner keeping the closure alive while the library may call it.
- **Structs by pointer**, and records holding a `Pointer` or a `String`. Records cross by value only, with number
  and `Bool` fields; `z_stream`, `struct tm` and the like need `ref` records and pointer fields.
- **Variadic functions** of a library (`sqlite3_mprintf`, `curl_easy_setopt`): the ABI for variadic arguments differs
  from fixed ones on arm64 macOS, and a declaration does not say which arguments they are. Those of the C library
  (`open`, `fcntl`, `ioctl`, `snprintf`, `snprintf_l`…) are known to the native programs of the self-hosted `frog`,
  which call them right on every system: `variadicFunctions` in `Tools/FletLlvm/Ir/ExternCalls.flet` lists those the
  headers of macOS, glibc, musl and Windows declare, to be completed when one is missing. The VM's `calli` cannot.
- **`char **` out-parameters** (`sqlite3_exec`'s error message): a string written back has an owner a declaration
  cannot name yet. Receive it as a `Pointer?` and release it with the library's function — reading it as text is
  the gap.
- **Borrowed handles.** A handle result always owns its pointer; a function returning a pointer it keeps is declared
  returning `Pointer`, which loses the handle's type. A `borrowed` marker for such results is the follow-up.

Since the extern blocks (FROGLET_SPEC.md §14.6.1–14.6.2), these are expressible:

- **Platform-width C types.** `CLong` and `CULong` are C's `long` and `unsigned long`: 64 bits on macOS and Linux, 32
  on 64-bit Windows, so zlib's `uLong` is `CULong` everywhere. A value that needs 64 bits is `FLET2005` on Windows.
  The native tier computes with a `UInt64` (Linux's `CULong`) only after converting it to `Int`, a checked conversion.
  `size_t` is `UInt64` (or `Int`, which every supported 64-bit ABI passes the same way) because Froglet targets
  64-bit platforms only.
- **Sentinel addresses.** `const SQLITE_TRANSIENT: Pointer = -1` in the block names the destructor address `-1`; a
  `Pointer` constant is a non-zero integer literal and nothing computes one, so `Pointer` still has no arithmetic.
- **Named numbers.** `const SQLITE_ROW: Int32 = 100`, `const Z_BUF_ERROR: Int32 = -5`: the facades have no magic
  numbers left.
- **Exported constants.** `export const`, or any constant of an `export extern` block, is imported like a function
  (`import sqlite_raw.*`): the generated raw module and the hand-written facade are two files.

## What a package author does

`frog bind` (FROGLET_SPEC.md §14.6.8) does steps 1, 2, 4 and 5 from the headers, and writes each choice it made into
`bind.rules` so the author can review and override it; the author writes step 3, the facade. By hand:

1. Declare the C API word for word in an `extern "lib" { ... }` block, in one module that nothing else imports from
   directly, with the library's constants under their C names.
2. Declare every owned pointer type as a `handle` with its release function; keep `Pointer` for borrowed ones.
3. Turn the library's error convention into `Result` values with the library's own message.
4. Mark every string result the library allocates with `free "its_release_function"`.
5. List the library in the package manifest (`native sqlite3`); the project grants the `ffi` capability.

The facades in `Examples/Froglet/interop/` — SQLite, zlib, curl, a C++ library and a Rust crate — follow exactly
these steps.

## Next steps

Not started; each is its own piece of work.

- **`frog bind` for Rust.** C and header-only C++ libraries are bound from their headers; a Rust crate still needs
  its `extern "C"` wrapper crate written by hand. Reading the crate's public API (rustdoc JSON) and generating that
  wrapper — `catch_unwind` around every body, `Box` handles, `CString` results — is the follow-up. A compile-time
  `import c "x.h"` stays deliberately off the list: it would make every build depend on a header and a clang on the
  building machine, change a program when a system header changes, and run a C preprocessor on untrusted package
  input. `frog bind` runs once, on the author's machine, and its output is reviewed like any source.
- **Callbacks**, **structs by pointer** and **variadic functions**, as described above, in that order: callbacks
  unlock `sqlite3_exec`, `qsort` and curl's write function; structs by pointer unlock `z_stream`; variadics are last
  because the VM's `calli` cannot express them.
