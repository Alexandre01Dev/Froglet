# Conformance cases: platforms (FROGLET_SPEC.md §15.4)

These cases are what an implementation of §15.4 must pass: the compiler (`Froglet`), `frog check` and
`frog build`, and later the language server. `Tests/Froglet.Tests/PlatformConformanceTests.cs` runs them all: each
check case's diagnostics on every compilation, its runs on the virtual machine, and the generate cases' files
(`FletSystemFiles`). The pieces have their own tests beside it (`PlatformTests`, `PlatformSystemFilesTests`), the
same selected programs run on typed IL and native C there, and `FrogPlatformsCliTests` drives the real `frog`.

Only one Froglet compiler exists, the C# one. LilyFrame's Rust code only reads `froglet.fletproj`
(`lilyframe-host/src/project.rs`, `grants.rs`), so it is held only to the manifest cases. Those are the cases whose
`froglet.fletproj` has a `capability` line, and it must keep reading them as it does today (device names are
ignored there).

## Layout

- `cases.json`: the manifest, `formatVersion` 1.
- `cases/<id>/`: one project per case: `froglet.fletproj`, `main.flet` (the entry: `startup main.flet root`) and
  the modules beside it.
- `cases/<id>/expected.txt`: the expected result.
- `cases/<id>/expected/`: for the `generate` cases, the expected native files.
- `make_cases.py`: writes `cases/` and `cases.json` from one table. **Edit the table, then run
  `python3 -I make_cases.py`**; do not edit the generated files by hand. A marker `⟪FLET4122⟫` (or `⟪FLET4122@linux⟫`)
  in the table stands just before the character a diagnostic is anchored at; the script removes it and writes the
  position.

## `cases.json`

| Field | Meaning |
|---|---|
| `id` | the folder's name, stable |
| `kind` | `check` (diagnostics, then runs) or `generate` (a native file) |
| `spec` | the section of `FROGLET_SPEC.md` the case holds an implementation to |
| `compileFor` | `"targeted"`: compile once for **each** targeted platform, and every compilation must give the same diagnostics, because checking does not depend on the machine (§15.4.3). A list such as `["windows"]`: compile for those platforms only (the cases without a `platforms` line, or with a broken one, and `compile-for-untargeted`) |
| `expected` | the `expected.txt` path |

## `expected.txt`

Line by line, in this order:

```text
# what the case shows
diagnostic <error|warning> <code> <file>:<line>:<column>[ <platform>,<platform>…]
run <platform>
  > <a line the program prints>
generate <platform> expected/<file>
```

- **`diagnostic`**: every diagnostic of the check, and nothing else, sorted by file (the manifest first), line,
  column and code.
  - Lines and columns start at 1. The position is the diagnostic's anchor (the "Anchor" column of §15.4.12).
  - The platforms are those whose program the diagnostic holds on. They are written in the order
    `windows macos linux android ios web`, and left out when the diagnostic does not depend on a platform (the
    manifest, a file or code for a platform not targeted, a contract).
  - The message is not compared, but it must name what §15.4 says it names.
- **`run`**: the program selected for that platform, run on the virtual machine, prints exactly these lines.
  - A case lists runs only when it has no error.
  - The runner allows running a program selected for another platform than the machine's. Its code uses only `std`
    and the two modules below, so the virtual machine can run it anywhere.
  - The exception is a case whose project requests `capability process`, because its programs start the system's
    commands. Each of its runs executes only on that platform's own machine, and is only compiled elsewhere.
  - Once lot P1 is in, the same programs run on typed IL and native C with the same output (the differential rule
    of `CLAUDE.md`).
- **`generate`**: `frog build --target <platform> --print-native-files` writes a file that **contains**
  `expected/<file>`.
  - Plists and XML are compared as documents: the keys of a dictionary and the attributes of an element in any
    order, extra keys and elements allowed.
  - A comment in the expected file may also list what must be absent.

## What the runner registers

As `frog` does for a LilyFrame project, the runner registers:

| Name | Kind | Platforms | Capability | Members |
|---|---|---|---|---|
| `testcamera` | native module | all | `camera` | `open(): Bool`, which returns `true` |
| `testhaptics` | native module | `mobile` | — | `buzz(): Void`, which prints `buzz` |
| `std.process` | native module (`StandardProcessModule`) | windows, macos, linux, android | `process` | `run`, `output` |
| `c`, `kernel32` | native libraries (`AllowNativeLibraries`): `c` is the C library of the machine | — | — | — |
| `fs`, `fs-read`, `pty`, `node`, `net`, `storage`, `clipboard-read`, `clipboard-write`, `trusted-bytecode`, `open-external`, `plugin`, `froglet-native` | host capabilities (`FletHostBuilder.AddCapability`) | — | — | — |

## The cases

| Group | Cases | Spec |
|---|---|---|
| Manifest and names | `manifest-*`, `compile-for-untargeted`, `no-platforms-line` | §15.4.1–15.4.3 |
| Per-platform files | `files-*` | §15.4.4 |
| Per-platform declarations | `decl-*` | §15.4.5 |
| `when platform` | `when-*` | §15.4.6 |
| Native modules | `native-module-*` | §15.4.7 |
| Capabilities and `std.permissions` | `capability-*`, `permissions-literal` | §15.4.8 |
| Settings | `settings-*` | §15.4.9 |
| Generation | `generate-ios`, `generate-android`, `generate-windows-exe` | §15.4.8–15.4.9 |
| Kernel families and precision | `decl-kernel-families`, `decl-ambiguous-families`, `decl-ambiguity-resolved`, `files-kernel-families`, `files-ambiguous`, `when-kernel-*` | §15.4.1, §15.4.4–15.4.6 |
| Native calls | `extern-kernel-variants`, `process-*` | §14.6, §15.4.5, §15.4.8 |

Two pairs show the user's own requirement, side by side, on the same code:

- `decl-abstract-complete` / `decl-abstract-missing-linux`: the project does not list `linux`, so nothing is required
  for it; once it does, the missing implementation is an error, on any machine.
- `decl-availability` / `decl-availability-in-when`: a phone-only function called from common code is an error on
  linux; inside a `phone` arm it is valid.
