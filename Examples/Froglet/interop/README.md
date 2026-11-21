# Calling C, C++ and Rust libraries from Froglet

Each folder is the facade a package would ship for one foreign library — the library's C API declared with
`extern`, word for word, behind ordinary Froglet classes and functions — and a `main.flet` that uses it. The same
programs run on the virtual machine, the typed IL tier and natively (`frog run --vm`, `--il`, `--native`), and
`Tests/Froglet.Tests/ForeignLibraryTests.cs` checks that all three agree. Who allocates and frees what across the
boundary is in [`Docs/froglet/ffi-ownership.md`](../../../Docs/froglet/ffi-ownership.md).

Each folder's `froglet.fletproj` lists the libraries its externs may load (`native sqlite3`), and a host has to
allow native code at all (`FletHostBuilder.AllowNativeLibraries`; the `frog` CLI does).

| Folder | Library | How to build it | What it shows |
|---|---|---|---|
| `sqlite/` | the system's SQLite (`libsqlite3`) | nothing to build: macOS ships it; on Linux install `libsqlite3-dev` | a handle through `ref Pointer?` out-parameters, statements with bound parameters, borrowed result strings, `using` |
| `zlib/` | the system's zlib (`libz`) | nothing to build: macOS ships it; on Linux install `zlib1g-dev` | a `ref List<UInt8>` output buffer and a `ref Int` length, CRC-32 |
| `curl/` | the system's libcurl | nothing to build: macOS ships it; on Linux install `libcurl4-openssl-dev` | owned strings released with `free "curl_free"`, a `ref Int32` out-length, no network |
| `cpp/` | `wordbag.cpp`, a C++ library | `clang++ -std=c++17 -O2 -shared -fPIC wordbag.cpp -o libwordbag.dylib` (`.so` on Linux) | std::string, std::vector and a class behind an `extern "C"` shim; C++ exceptions caught in the shim, never crossing |
| `rust/` | the `frogrs` crate | `cargo build --offline --release`, then copy `target/release/libfrogrs.dylib` (`.so` on Linux) here; a native binary links `target/release/libfrogrs.a` | a cdylib and a staticlib, pointer-and-length strings in, Rust-owned strings out, an opaque handle, panics caught with `catch_unwind` |

A library built next to a `main.flet` is found by its logical name (`libwordbag.dylib` for `extern "wordbag"`);
a package manager maps the name to its own file instead, with `FletNativeLibraryOptions.Map`.

What `extern` cannot do yet — callbacks, structs by pointer, variadic functions such as `curl_easy_setopt` — is
listed at the end of the ownership page, with what each needs.
