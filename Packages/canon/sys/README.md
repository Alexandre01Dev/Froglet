# canon.sys

The system layer under Froglet Canon: the C ABI of **frogsys**, a Rust crate (`frogsys/`) over Rust's standard
library, built by `frog` with cargo for the installing platform. Its crates (`ring`, `rustls`, `webpki-roots`,
`libsqlite3-sys` with SQLite bundled, `zstd`) come from crates.io: once fetched (`cargo fetch` in `frogsys/`), it
builds offline. It needs cargo and a stable rustc, and a C compiler for SQLite and zstd (clang or gcc; on Windows with
the MSVC target, the Visual C++ build tools).

Programs do not import it: `canon.fs`, `canon.process` and `canon.text.number` wrap it in Froglet and turn every
failure into a `Result`.

## The contract

- Every function returns a value that says it failed (`-1`, `false`, a null pointer); the cause is then
  `fsys_error_code()` (one of the `FSYS_E_*` constants) and `fsys_error_message()`, per thread.
- A Rust panic never crosses the ABI: it becomes `FSYS_E_PANIC`.
- Strings are UTF-8 and NUL-terminated; a returned string is freed with `fsys_string_free`, a returned buffer with
  `fsys_buf_free`, a file with `fsys_file_close`, a child process with `fsys_child_free` (the extern block declares
  them, so Froglet frees them itself).
- `fsys_abi_version()` is `4` (`ABI_VERSION`); `checkAbi()` compares it with the version the Froglet side was
  written for.

```froglet
import canon.sys.{ABI_VERSION, FSYS_E_NOT_FOUND, SysFailure, checkAbi, lastFailure, fsys_abi_version, fsys_dir_list,
    splitNul, joinNul, holdsNul};

checkAbi();
print(fsys_abi_version() == ABI_VERSION);
// A failed call answers null (or -1, or a status); the cause is kept for the thread.
if (fsys_dir_list("no-such-folder/inside-none") == null) {
    SysFailure failure = lastFailure();
    print(failure.code == FSYS_E_NOT_FOUND, failure.message.length > 0);
}
List<UInt8> bytes = joinNul(["frog", "toad"]);
print(bytes.length, splitNul(bytes), holdsNul("frog"));
```

```output
true
true true
9 [frog, toad] false
```
