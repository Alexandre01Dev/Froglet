# Calling C, C++ and Rust libraries from Froglet

A header beside a program is a module by itself, and so is the header of an installed library, with nothing to declare:
`import c "sqlite3.h" as sqlite` ([Examples/Interop](../../Interop), [Docs/froglet/interop.md](../../../Docs/froglet/interop.md)).
This folder shows the other way, `extern` blocks written by hand, for a facade that chooses its own names and rules.

Each folder is the facade a package would ship for one foreign library — the library's C API declared with
`extern`, word for word, behind ordinary Froglet classes and functions — and a `main.flet` that uses it. The same
programs run on the virtual machine, the typed IL tier and natively (`frog run --vm`, `--il`, `--native`), and
`Tests/Froglet.Tests/ForeignLibraryTests.cs` checks that all three agree. Who allocates and frees what across the
boundary is in [`Docs/froglet/ffi-ownership.md`](../../../Docs/froglet/ffi-ownership.md).

Each folder's `project.pad` lists the libraries its externs may load (`native sqlite3`), and a host has to
allow native code at all (`FletHostBuilder.AllowNativeLibraries`; the `frog` CLI does).

| Folder | Library | How to build it | What it shows |
|---|---|---|---|
| `sqlite/` | the system's SQLite (`libsqlite3`) | nothing to build: macOS ships it; on Linux install `libsqlite3-dev` | the binding `frog bind` wrote from `sqlite3.h` (`sqlite3_raw.flet`, `abi_check.c`, `bind.rules`) and a hand-written facade over it (`sqlite3.flet`): two handles (`Connection`, `Prepared`) filled through `ref` out-parameters and released by `dispose`, imported constants including `SQLITE_TRANSIENT`, bound parameters, borrowed result strings, `using` |
| `zlib/` | the system's zlib (`libz`) | nothing to build: macOS ships it; on Linux install `zlib1g-dev` | a `ref List<UInt8>` output buffer sized with `resize` and cut with `truncate`, a `ref CULong` length, `toUtf8`/`fromUtf8`, named error codes, CRC-32 |
| `curl/` | the system's libcurl | nothing to build: macOS ships it; on Linux install `libcurl4-openssl-dev` | owned strings released with `free "curl_free"`, a `ref Int32` out-length, no network |
| `cpp/` | `wordbag.cpp`, a C++ library | `clang++ -std=c++17 -O2 -shared -fPIC wordbag.cpp -o libwordbag.dylib` (`.so` on Linux) | std::string, std::vector and a class behind an `extern "C"` shim; C++ exceptions caught in the shim, never crossing |
| `rust/` | the `frogrs` crate | `cargo build --offline --release`, then copy `target/release/libfrogrs.dylib` (`.so` on Linux) here; a native binary links `target/release/libfrogrs.a` | a cdylib and a staticlib, pointer-and-length strings in (`utf8Length`), Rust-owned strings out, an opaque handle, panics caught with `catch_unwind` |

## Generating the extern block: `frog bind`

The zlib, curl, C++ and Rust folders declare their C API by hand; `sqlite/` shows the other way. `frog bind` read
SQLite's header with clang and wrote the API as it is, word for word, into `sqlite3_raw.flet` — 227 functions, 473
constants, five handles, and a `// skipped:` line with its reason for each of the 86 declarations Froglet cannot call
yet (callbacks, variadics, structs by pointer). `bind.rules` holds what the author decided:

```
lang c
lib sqlite3
header <sqlite3.h>
handle sqlite3 Connection close sqlite3_close_v2
handle sqlite3_stmt Prepared close sqlite3_finalize
param sqlite3_bind_text arg5 Pointer
free sqlite3_expanded_sql sqlite3_free
```

followed by every default frog bind chose, commented, ready to uncomment and change. The facade, `sqlite3.flet`, is
the part a person writes: Results, classes, `using`. To regenerate after upgrading SQLite, and to verify a committed
binding still matches the installed header (in CI, say):

```
frog bind --out Examples/Froglet/interop/sqlite
frog bind --check --out Examples/Froglet/interop/sqlite
```

The check fails if a generated file differs, if `project.pad` lacks `capabilities ffi` or the `native` entry, or
if `abi_check.c` — which asserts every constant, every function's type and every scalar's width against the header —
no longer compiles. The committed files match SQLite 3.46; another version regenerates to a different, reviewable
diff. A header-only C library (`implementation STB_IMAGE_IMPLEMENTATION`) or C++ library (`--lang c++`) gets a shim
compiled with the package as well; FROGLET_SPEC.md §14.6.8 has the whole contract.

A library built next to a `main.flet` is found by its logical name (`libwordbag.dylib` for `extern "wordbag"`);
a package manager maps the name to its own file instead, with `FletNativeLibraryOptions.Map`.

What `extern` cannot do yet — callbacks, structs by pointer, variadic functions such as `curl_easy_setopt` — is
listed at the end of the ownership page, with what each needs.
