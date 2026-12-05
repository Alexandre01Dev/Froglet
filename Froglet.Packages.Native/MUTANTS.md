# Mutation testing of frog bind

Tool: Stryker.NET 5.2.0 on `Froglet.Packages.Native/Bind` (the `frog bind` command: header readers, planners, writer,
check), with the tests of `Tests/Froglet.Tests/FrogBindTests.cs`, on the Linux VM (clang 19, gcc 14). Configuration:
per-test coverage, concurrency 4, `test-case-filter FullyQualifiedName~FrogBindTests`.

```bash
cd Froglet.Packages.Native   # stryker-config.json is there; its mutate list is the last pass's
LD_LIBRARY_PATH=<folder with libsqlite3.so> dotnet stryker --config-file stryker-config.json
```

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`; mutants that do not compile and
mutants Stryker ignores (outside the `mutate` list, or in a block another mutant already covers) are not counted.

| Pass | Files mutated | Created | Tested | Killed | Timeout | Survived | Not covered | Score |
|---|---|---|---|---|---|---|---|---|
| 1 (46806b6…24ad0eb, the first tests) | all of `Bind/` (10 files) | 4739 | 2548 | 1547 | 3 | 998 | 664 | 48.3 % |
| 2 (golden files, edges and cppedges fixtures, rule errors) | 7 files with the most survivors | 4836 | 2669 | 2125 | 3 | 541 | 240 | 73.2 % |
| 3 (C and C++ type tables, names, write/check statuses, probe header) | @PASS3FILES@ | @PASS3@ |

Passes 2 and 3 follow the rule for the VM's shared heavy queue: a later pass mutates only the files that still had
survivors (the `mutate` list of `stryker-config.json`), and each pass's count is in the table.

Pass 2, file by file:

| File | Killed | Timeout | Survived | Not covered | Score |
|---|---|---|---|---|---|
| BindWriter.cs | 278 | 0 | 19 | 10 | 90.6 % |
| CppBind.cs | 714 | 0 | 160 | 42 | 77.9 % |
| CBindPlanner.cs | 438 | 1 | 60 | 83 | 75.4 % |
| CHeaderReader.cs | 354 | 2 | 94 | 47 | 71.6 % |
| CTypes.cs | 155 | 0 | 74 | 12 | 64.3 % |
| BindPlan.cs | 78 | 0 | 55 | 5 | 56.5 % |
| FrogBind.cs | 108 | 0 | 79 | 41 | 47.4 % |

@PASS3TABLE@

## Defects the new tests found (all fixed)

Found while writing the tests for passes 2 and 3, each now covered by a test:

- **A committed file held a path of the machine that wrote it.** A record with an anonymous member was skipped with
  clang's spelling of the member's type, `(anonymous at /home/…/x.h:3:9)`, so `frog bind --check` failed on any other
  machine. The reason is now "it has an anonymous member", and no `// skipped:` line keeps such a path.
- **The ABI check missed a field that changed type.** A record's layout check (size, offsets) passed when a field went
  from `int32_t` to `uint32_t`; abi_check now asserts each field's width and signedness.
- **64-bit macro values and explicit C++ enum values were read wrong** when clang wrapped the constant in an
  `ImplicitCastExpr`.
- **A `const unsigned char *` text result became a Pointer** (SQLite's column text): it is a `String?` again; a mutable
  `unsigned char *` (stb_image's pixels) stays a byte buffer.
- **An all-positive C enum failed abi_check**: clang makes it unsigned, so enums are checked by width only.
- **A library's own warnings failed the checks** (a `static` function in a header under `-Werror`): header includes are
  wrapped in diagnostic pushes.
- **The shim was checked with include folders frog install never passes.** The check now compiles it exactly as install
  builds it (`-D` only), and frog bind says so when a shim needs an include folder.
- **A C++ span parameter lost its `const`**, and **nested namespaces were read twice** (a function was "taken").
- **The C++ checks used C++17** while the reader and the builder use C++20 (`<span>`).
- **A handle could be released twice**: `sqlite3_close` stayed callable beside `close sqlite3_close_v2`. A second
  release of a handled record is now skipped with its reason.
- **Rules that could not apply were silent**: a `free` rule on a function returning `int64_t`, an `owned` rule on a
  string result. They are errors naming what they apply to; a `free`/`owned` rule on a non-string pointer was reported
  twice; a `param` rule on a skipped function said the parameter was missing instead of saying the function is skipped.
- **A function returning a function pointer was listed as `void (*(void)) f(int)`**; it is `void (*f(void))(int)`.
- **`__attribute__((aligned(8)))` in a type** was stripped up to its first `))`, leaving `)` and an unknown type.
- Dead code removed: the unsigned-enum branch (the reader marks a constant unsigned only above Int64.MaxValue, and
  those are skipped).

## The remaining mutants, by class

The survivors left after pass 2 in the files pass 3 did not mutate again (BindWriter, CHeaderReader), and those pass 3
left, fall into these classes. They were read one by one; none hides a wrong binding.

- **Equivalent: `ConfigureAwait(false)` → `true`** (about 30). frog bind runs on the CLI, with no synchronization
  context: both continue on the thread pool.
- **Unobservable: temporary folders.** `Directory.Delete(work)` removed, or the folder name of
  `CreateTempSubdirectory("frog-bind…")` emptied: only a leftover temporary folder changes.
- **Equivalent: shortcut tables.** `KnownNames` in CTypes and `Scalars` in CppBind map `int64_t`, `size_t`, … directly.
  Removing an entry from what clang actually prints usually falls through to the typedef chain, which reaches the same
  scalar (`int64_t` → `long` → … on Linux; the type theory pins the direct path). The ones still surviving are
  spellings clang prints only on other targets.
- **Unreachable defensive branches.** `depth > 32` typedef nesting (C forbids cycles; the theory makes a cycle on
  purpose), `words.Count == 0` after qualifiers, `star > 0` (a type never starts with `*`), "line endings differ" (the
  comparison normalizes CRLF first).
- **Order-only mutations.** `OrderBy` / `ThenBy` on lists that are already ordered by the reader (clang's declaration
  order), or sorted again before writing; `FirstOrDefault` → `First` where the item always exists.
- **The `Used` flag of rule kinds that are never reported unused** (`handle`, `implementation`, `instantiate`): their
  misuse is reported where they are applied, so the flag changes nothing.
- **Message details on paths that only a broken clang reaches**: the JSON reader's "clang printed no AST", a missing
  `inner`, a C++ declaration kind clang 19 does not emit.
- **Hint texts** (the second line of an error, "→ …") that the CLI prints but the library tests do not compare.

## Not covered on this machine

- The Windows and macOS spellings (`va_list` as `char *`, `long` as 32 bits on Windows) and their goldens: the golden
  theory runs on Linux x86-64 only.
- `FrogForeignLibraryTests.AHeaderOnlyCppLibraryBehindAShimNeverLetsAnExceptionCrossIntoFroglet` fails on the VM
  (it passed in an earlier run on 2026-12-05): `FrogNativeBuilder` compiles a C++ shim with clang++ and
  `-stdlib=libc++`, and libc++'s headers are no longer installed (no `/usr/include/c++/v1`, no
  `/usr/lib/llvm-19/include/c++/v1`; Debian clang 19.1.7). This branch does not change the native builder.

  ```text
  $ clang++ -std=c++20 -stdlib=libc++ -fsyntax-only libcxx.cpp      # libcxx.cpp: #include <cstddef>
  libcxx.cpp:1:10: fatal error: 'cstddef' file not found
      1 | #include <cstddef>
        |          ^~~~~~~~~
  1 error generated.
  ```

  In the test, frog install reports it as: `clang++ could not build the native library 'stats' of stats 1.0.0:
  …/.frog/packages/stats/shim/shim.cpp:2:10: fatal error: 'cstddef' file not found`. Installing `libc++-19-dev`
  (and `libc++abi-19-dev`) on the VM should restore it.
