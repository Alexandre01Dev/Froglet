# Who owns what across `extern`

Froglet calls C, C++, Rust and anything else that exports C symbols through `extern` (FROGLET_SPEC.md §14.6). The
three tiers — the virtual machine, the typed IL tier and native C (CCMEL) — make the same call to the same symbol,
and they agree on one set of rules about memory: who allocates each value that crosses, who frees it, and how long
a pointer stays valid. This page is those rules. Each one is checked on all three tiers by
`Tests/Froglet.Tests/ForeignLibraryTests.cs`; the native runs are under AddressSanitizer and
UndefinedBehaviorSanitizer and must end with no live Froglet cell.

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
| a `Pointer` result (a handle) | `void *` | the library | the program, through the library's own function | until it is released |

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
  length. Froglet's standard library has no UTF-8 length yet, so the facade asks libc: `strlen(text)` measures the
  very copy the next call receives (`Examples/Froglet/interop/rust/frogrs.flet`). A `std` UTF-8 length and
  String↔bytes conversion are the follow-up that removes that detour.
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
- A handle has one owner, the facade object that wraps it. The facade releases it with the library's own
  destroy function in `dispose()`, and a class that is `Disposable` is released by `using` on every way out of its
  block. Set the field to `null` after releasing, so a second `dispose` does nothing.
- Never free a handle with another library's allocator, and never use it after its release: Froglet cannot see
  inside the library, so a dangling handle is undefined behaviour in the library, not a Froglet error.

## Out-parameters (`ref`)

A `ref` parameter is one C pointer to the argument's storage. For a scalar the native tier passes the variable's
own address (its type is the parameter's, since refs are invariant); the VM and IL pass a cell holding the value.
Either way, what the library wrote is what the variable holds once the call returns. `ref p: Pointer?` is the
`sqlite3 **ppDb` of `sqlite3_open_v2`; `ref n: Int` is zlib's `uLongf *destLen`. A `UInt64` written back above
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
- **Variadic functions** (`printf`, `sqlite3_mprintf`, `curl_easy_setopt`): the native tier could call them, the VM's
  `calli` cannot, and the ABI for variadic arguments differs from fixed ones on arm64 macOS.
- **`char **` out-parameters** (`sqlite3_exec`'s error message): a string written back has an owner a declaration
  cannot name yet. Receive it as a `Pointer?` and release it with the library's function — reading it as text is
  the gap.
- **Platform-width C types.** C's `long` / `unsigned long` is 64 bits on macOS and Linux and 32 on 64-bit Windows,
  so zlib's `uLong` is `Int` here and something else there. A `CLong`-style name, or per-platform declarations in a
  package, is needed before such a facade is portable. `size_t` is `UInt64` (or `Int`, which every supported
  64-bit ABI passes the same way) because Froglet targets 64-bit platforms only.
- **Sentinel addresses.** `SQLITE_TRANSIENT` is the destructor address `-1`; the facade passes it as an `Int`,
  which the C ABI carries exactly as the pointer. A way to name such constants as `Pointer` values would be cleaner.

## What a package author does

1. Declare the C API word for word with `extern`, in one module that nothing else imports from directly.
2. Wrap every handle in a `Disposable` class whose `dispose` releases it and forgets it.
3. Turn the library's error convention into `Result` values with the library's own message.
4. Mark every string result the library allocates with `free "its_release_function"`.
5. List the library in the package manifest (`native sqlite3`); the project grants the `ffi` capability.

The facades in `Examples/Froglet/interop/` — SQLite, zlib, curl, a C++ library and a Rust crate — follow exactly
these steps.
