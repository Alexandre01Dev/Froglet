# std.fs

`std.fs` reads and writes text files and lists folders, within the folders the project grants. Every call is checked
at run time against the application's `capability fs` and `capability fs-read` lines; anything outside them is
refused.

## Use it

```flet
include std.fs as fs;
```

## Example

With `capability fs "saves"` in the application's `project.pad`:

```flet
include std.fs as fs;

fs.writeText("saves/slot1.txt", "level 3");
print(fs.readText("saves/slot1.txt"));     // level 3
print(fs.exists("saves/slot2.txt"));       // false
print(fs.list("saves"));                   // [slot1.txt]
```

## Functions

| Function | Does |
|---|---|
| `readText(path: String): String` | reads a whole UTF-8 text file (at most 64 MiB) |
| `writeText(path: String, text: String)` | writes a UTF-8 text file, without a byte order mark, replacing it if it exists |
| `exists(path: String): Bool` | whether a file or a folder is there |
| `list(folder: String): List<String>` | the names in a folder, sorted |
| `createFolder(folder: String)` | creates a folder and the missing folders above it; nothing if it is there; a file of that name fails |
| `readBytes(path: String): List<UInt8>` | reads a whole file as bytes (at most 64 MiB) |
| `writeBytes(path: String, bytes: List<UInt8>)` | writes bytes, each from 0 to 255, replacing the file if it exists |

Paths:

- A relative path is taken from the folder of the project's manifest, not from wherever the program was started. In a native
  program that `frog build` made, it is taken from the folder the program is in: move the program with its files.
- Links and junctions are resolved before the check, so a link inside a granted folder that leads outside it is
  refused. Device and share paths are never granted (`/dev`, `/proc`, `/sys`; `NUL`, `COM1` and `\\server\share` on
  Windows).

Failures, at run time:

- FLET3006: the path is outside the folders granted (to read, or to write for `writeText`). The message names the
  line to add to the manifest.
- FLET3005: the file cannot be read, written or listed, or is larger than 64 MiB. A program that `frog build` made says in
  which folder it looked for a relative path.
- FLET3002: the path is empty or holds a NUL character, or `writeText`'s text is not a String.

## Capabilities

The module stands for the `fs` capability, at two levels.

**What the application grants.** The application's `project.pad` names its folders, relative to the manifest, or to the
program that `frog build` made:

```text
project app {
    capability fs "saves"                  // read and write, in that folder and below
    capability fs-read "assets", "config"  // read only
}
```

- `capability fs` or `fs-read` with no words grants the manifest's own folder; in what `frog build` made, the whole folder the
  program is in, wherever it is moved: `frog build` warns of it.
- With neither line, `frog run` and `frog test` grant no folder: every call fails with FLET3006.
- `forbid fs` refuses the capability to the whole project; with a `capability fs` or `fs-read` line as well, the
  manifest contradicts itself (FLET1526).

**What a library package declares.** A package whose code includes `std.fs` declares `capabilities fs` in its own
`project.pad`; without it the package does not compile (FLET1736). `frog add` grants it in the project's `frog.lock`
and says so; a later version that starts asking for `fs` must be approved again.

A command-line tool's `sandbox { fs = [...], fs-read = [...] }` block narrows the places further for that tool
(`cwd`, `project`, `data`, `temp`); it never widens them.

## Where it runs

Platforms: windows, macos, linux, android.

Docs/PACKAGES.md, "What a running program may reach", and FROGLET_SPEC.md §15.4.8 describe the run-time grants that
`std.fs`, `std.env` and `http` share.
