# canon.sys

The system layer under Froglet Canon: the C ABI of **frogsys**, a Rust crate (`frogsys/`) over Rust's standard
library, built by `frog` with cargo for the installing platform. It has no dependencies and builds offline.

Programs do not import it: `canon.fs`, `canon.process` and `canon.text.number` wrap it in Froglet and turn every
failure into a `Result`.

## The contract

- Every function returns a value that says it failed (`-1`, `false`, a null pointer); the cause is then
  `fsys_error_code()` (one of the `FSYS_E_*` constants) and `fsys_error_message()`, per thread.
- A Rust panic never crosses the ABI: it becomes `FSYS_E_PANIC`.
- Strings are UTF-8 and NUL-terminated; a returned string is freed with `fsys_string_free`, a returned buffer with
  `fsys_buf_free`, a file with `fsys_file_close`, a child process with `fsys_child_free` (the extern block declares
  them, so Froglet frees them itself).
- `fsys_abi_version()` is `1`; [`checkAbi()`] compares it with the version the Froglet side was written for.
