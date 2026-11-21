# Froglet packages and the `frog` tool

Froglet libraries are published, versioned and installed with **`frog`**, the one command-line tool of the
language: it also creates projects (`frog new`), runs, checks and tests them (`frog run`, `frog check`,
`frog test`) and explains diagnostics (`frog explain`); see [Running Froglet with `frog`](../Froglet/README.md#running-froglet-with-frog). A project declares its dependencies with SemVer ranges in its existing `froglet.fletproj`; `frog`
resolves them against a registry, pins the result in a deterministic `frog.lock` with integrity hashes,
unpacks the packages into `.frog/packages/`, and the compiler resolves `import` / `include` through them.

```text
froglet.fletproj   ──frog install──▶   frog.lock          (committed: exact versions + sha256)
  dependency json ^1.2                 .frog/packages/    (not committed: unpacked packages)
                                              │
                         import json.{parse}  ▼  compiler + VM
```

**Why `frog`.** The mascot, the engine (FrogEngine) and the language (Froglet) are frogs; a four-letter
command is quick to type and reads naturally (`frog add json`, `frog publish`). Like `cargo` or `go`, it is
named after the ecosystem rather than after one task, which is what let it become the whole toolchain. Nothing else
in the repository or on a usual `PATH` is called `frog`; `Tools/FrogletCli` is only a deprecated alias of `frog run`.

## Installing `frog` (no .NET needed)

`frog` ships as one self-contained executable per platform: the .NET runtime travels inside the file, so the
people who use it — `frog run` included — install nothing else.

For people who use it, one line:

```bash
curl -fsSL <release address>/install.sh | sh        # macOS, Linux
irm <release address>/install.ps1 | iex             # Windows PowerShell
```

The script downloads `frog-<platform>.tar.gz` (`.zip` on Windows) from `FROG_DOWNLOAD_BASE`, by default the latest
release of the repository on its GitLab, checks it against the `.sha256` published beside it, runs the binary
once before installing it into `~/.frog/bin` (`$FROG_HOME/bin`), then asks on the terminal before adding that folder
to `PATH` in the shell's startup file (`~/.zshrc`, `~/.bash_profile` on macOS or `~/.bashrc` on Linux, fish's
`conf.d`, else `~/.profile`; the user PATH on Windows). `sh -s -- --yes` adds it without asking,
`--no-modify-path` never writes, and without a terminal nothing is written: the line to add is printed instead.
`--from <archive|binary|url>` installs a file already at hand, and Apple Silicon gets the arm64 build even from
a Rosetta shell. Running it again replaces frog and never writes the PATH line twice.

For people who build it:

```bash
Tools/FrogCli/publish.sh                       # this machine's platform → artifacts/frog/<rid>/frog
Tools/FrogCli/publish.sh osx-arm64 linux-x64 win-x64   # or: all
installer/frog/install.sh                      # from a checkout: installs that build into ~/.frog/bin
```

`publish.sh` leaves in `artifacts/frog/` exactly what a release offers: each archive, its `.sha256`, `install.sh`
and `install.ps1`; publishing a release with those files is what makes the one-line install work. Building needs
the .NET SDK; running does not. Each build is one file (about 35 MB, 30 MB as an archive), runs with invariant
globalization, so it needs no ICU on minimal Linux systems either, and carries the JIT, so the VM and the IL tier
both work. `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`, `win-x64` and `win-arm64` are supported targets
(musl Linux is not yet). During development, `dotnet run --project Tools/FrogCli -- <command>` still works.

## Quick start

```bash
frog new weather           # a new project in ./weather (or `frog init` in an existing folder)
cd weather
frog add json              # adds `dependency json ^<latest>` and installs it
frog run                   # installs if needed, compiles, runs on the VM
frog test                  # runs the *_test.flet files
```

Publishing a library:

```bash
frog new text --template lib   # text.flet holds the exported API, text_test.flet tests it
frog publish --dry-run     # shows the archive without sending it
frog publish               # to the configured registry (default: ~/.frog/registry)
```

The [sample](../Examples/FrogPackages/README.md) runs the whole loop against a self-hosted HTTP registry:
`Examples/FrogPackages/run-sample.sh`.

## The manifest: `froglet.fletproj`

The package lines extend the existing line-oriented manifest (§15.1 of `FROGLET_SPEC.md`); `#` starts a
comment, a trailing `;` is allowed, and every other declaration (`include`, `feature`, `startup`, `edition`,
`package`) keeps its meaning.

```text
# froglet.fletproj
name        weather                   # package name, required to publish
version     1.2.0                     # full SemVer, required to publish
froglet     0.1                       # minimum Froglet language version
description Weather forecasts for your games
license     MIT
author      Ada Lovelace              # repeatable
repository  https://example.org/weather
keywords    weather game              # search terms
registry    http://localhost:4873     # optional: the registry this project uses

include std
startup main.flet root

dependency json   ^1.2.0
dependency text   >=0.3.0 <0.5.0

native sqlite3 osx-arm64  native/osx-arm64/libsqlite3.dylib
native sqlite3 linux-x64  native/linux-x64/libsqlite3.so
native sqlite3 win-x64    native/win-x64/sqlite3.dll
```

| Line | Value | Rules |
|------|-------|-------|
| `name` | package name | lowercase letters, digits and `_`, starting with a letter, ≤ 64 chars, not a Froglet keyword. It is also the **import root** of the package (`import weather.…`). `FLET1513` |
| `version` | SemVer | full `major.minor.patch[-prerelease][+build]`. `FLET1514` |
| `froglet` | `major.minor` | the language version the package needs; a newer value than the compiler implements is an error. `FLET1515` |
| `description`, `license`, `repository` | rest of the line | free text (no `#`). |
| `author` | rest of the line | repeatable. |
| `keywords` | words | duplicates ignored. |
| `registry` | URL or folder | relative folders resolve against the manifest. `FLET1518` |
| `dependency` | `<name> <range>` | the range is the rest of the line; one line per package; a package cannot depend on itself. `FLET1516` |
| `native` | `<library>` or `<library> <platform> <path>` | see [Native libraries](#native-libraries). `FLET1512` |

Single-value lines may appear once (`FLET1517`). A project becomes publishable once it has `name` and
`version`; an application may declare dependencies without either.

Lines a host claims through `IFletManifestDirectiveProvider` (the Studio's `web`, …) are allowed in a package:
when a package is consumed as a dependency, or read by `frog`, its manifest is parsed tolerantly and those lines
are skipped (`FletProjectManifest.ParsePackageManifest`).

### Version ranges

Dependency ranges follow npm semantics (`FletVersionRange`):

| Range | Means |
|-------|-------|
| `1.2.3`, `=1.2.3` | exactly 1.2.3 |
| `^1.2.3` | `>=1.2.3 <2.0.0` — for `0.x`, `^0.2.3` is `<0.3.0` and `^0.0.3` is `<0.0.4` |
| `~1.2.3`, `~1.2` | `>=1.2.3 <1.3.0` |
| `1.2`, `1.2.x`, `1.2.*` | `>=1.2.0 <1.3.0` |
| `1`, `1.x` | `>=1.0.0 <2.0.0` |
| `*` | any release |
| `>=1.2 <1.5`, `>1.2`, `<=1.4` | comparators; space means *and* |
| `1.2.0 - 1.4` | hyphen range, inclusive; a partial upper bound covers its whole line (`<1.5.0`) |
| `^1.0 \|\| ^3.0` | either alternative |

Prereleases are never picked by accident: `1.3.0-beta` only satisfies a range that names a prerelease of
`1.3.0` itself (`>=1.3.0-beta.1`). Build metadata does not affect precedence.

> The JSON *language-extension* packages (`package <path>` lines, `froglet-package.json`, `froglet.lock`)
> keep their own, narrower constraint grammar (`FletVersionConstraint`). They are a different mechanism —
> declarative syntax extensions — and are unaffected by library packages.

### Native libraries

```text
native <library>                              # authorizes the library for `extern` (C FFI)
native <library> <platform> <relative-path>   # also declares the file shipped for one platform
```

The short form is the C FFI's project opt-in: it names a library an `extern "…"` declaration may load (a
logical name such as `m`, or a quoted path), and `FletProjectManifest.NativeLibraries` lists every library a
`native` line names. The long form declares the file a package ships for a native library on one platform, and
authorizes that library as well. Platforms are .NET runtime
identifiers: `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64`, `browser-wasm`. The path
is relative to the package root and cannot leave it. One line per (library, platform).

The package manager only **declares** them: they travel inside the archive, `frog publish` warns when a declared
file is missing, `frog install` warns when a package has no build for the current platform. Loading belongs to
the C FFI, which reads them from the compiler side:

```csharp
FletInstalledPackage package = …;              // from FletProjectSettings.InstalledPackages
foreach (FletNativeLibrary library in package.NativeLibraries)   // absolute paths
    if (library.Platform == FletNativeLibrary.CurrentPlatform) …
```

`FletPackageMetadata.NativeLibrariesFor(platform)` filters the manifest's own declarations.

## The lockfile: `frog.lock`

`frog.lock` is written next to the manifest and is meant to be committed. It is JSON, format 1:

```json
{
  "formatVersion": 1,
  "requires": {
    "json": "^1.0.0"
  },
  "packages": {
    "json": {
      "version": "1.0.0",
      "integrity": "sha256:62d4faeac63b…",
      "froglet": "0.1",
      "dependencies": {
        "text": "0.1.0"
      }
    },
    "text": {
      "version": "0.1.0",
      "integrity": "sha256:d500bfb1087b…",
      "froglet": "0.1",
      "dependencies": {}
    }
  }
}
```

* `requires` — the manifest's dependency ranges when the lock was computed; a difference means the lock is
  out of date.
* `packages` — every package of the graph: exact version, `sha256:` of the exact archive bytes, the language
  version it declared, and the exact version each of its dependencies resolved to.

The bytes are a pure function of the content: keys in ordinal order, two-space indentation, LF, final
newline. The same resolution writes the same file on every machine, regardless of manifest order or registry
listing order. The lock records **no registry URL**: packages are content-addressed by their integrity, so any
registry serving the same bytes satisfies it (as with Go's `go.sum`).

## Installation layout and compilation

```text
my-project/
  froglet.fletproj
  frog.lock
  .frog/                 ← add to .gitignore (frog new and frog init do)
    state.json           what is unpacked, by integrity
    packages/
      json/              the json archive, unpacked
        froglet.fletproj
        json.flet        → import json.{…}
        json/format.flet → import json.format.{…}
      text/
~/.frog/                 FROG_HOME
  cache/<sha256>.zip     content-addressed archive cache, shared by all projects
  registry/              the default local registry
```

**Resolution of `import` / `include` in the compiler.** A package folder is a source root that owns the
namespace of its name. For a dotted module path:

1. the importing module's own root wins: the project's entry folder for project modules, the package folder for
   package modules (unchanged behaviour for existing projects);
2. otherwise, if the first segment names an installed package, the module resolves inside that package
   (`json` → `json.flet`, `json.format` → `json/format.flet`), **provided the importer declares it**: the
   project its manifest's dependencies, a package its own. Importing a merely transitive package is an error
   (`FLET1734`) that suggests `frog add`.

Modules of a package compile with the package's own `include` auto-includes, not the consumer's; an
auto-include the host does not register is `FLET1735`.

Before compiling, the compiler checks the install against the lock (`FletInstalledPackageSet.Load`) and never
downloads anything:

| Code | Meaning |
|------|---------|
| `FLET1730` | the manifest declares dependencies but there is no `frog.lock` |
| `FLET1731` | `frog.lock` is malformed |
| `FLET1732` | `frog.lock` does not match the manifest's dependencies |
| `FLET1733` | a locked package is missing from `.frog/packages` or differs from the lock |
| `FLET1734` | a module imports a package it does not declare |
| `FLET1735` | a package auto-includes a native module the host does not register |

Each message ends with what to run (`frog install`, `frog add …`). Projects without dependencies and without a
lock compile exactly as before.

**Contracts of a package's natives, and editor navigation.** A package whose host provides natives may ship
their `.fleti` contracts, in the package folder or its `interfaces/` folder (`.frog/packages/sensors/interfaces/
sensors.fleti`). The language server registers them for analysis (hover, completion, no false "undefined name")
and Ctrl/Cmd-click on one of those natives opens its declaration there. A package written in Froglet needs
nothing: go-to-definition on an imported name — or on the name inside `import json.{field}`, or on a module path —
opens the package's real `.flet` source, resolved by the rules above. See `Editors/PARITY.md`, "Go to definition on
natives".

## Commands

| Command | What it does |
|---------|--------------|
| `frog new <name> [--template app\|lib\|game\|web]` | Creates a project in a new folder from a template: the manifest, `main.flet`, a module with its `*_test.flet`, a README and a `.gitignore` with `.frog/`. It runs and passes its tests as created. `--lib` is `--template lib`. |
| `frog init [folder] [--template …]` | Makes a project of the current (or named) folder: one that already holds `.flet` files only gains a manifest and a `.gitignore`; an empty one gets the whole template. |
| `frog check [file.flet…]` | Compiles without running: the project's entry points (the file `frog run` starts, `<name>.flet`, every test file) and all they import, or the files given. Prints each diagnostic with its source line. |
| `frog test [file\|folder…] [--max-instructions N]` | Runs the `*_test.flet` files. Each top-level function named `test…` without parameters is a test, run on a fresh VM after the file's top-level code; it fails by throwing (the standard library has no `assert` yet). What a test prints is shown when it fails. |
| `frog explain [<code>] [--json]` | What a diagnostic code means and how to fix it; thirty common codes come with a failing and a fixed program. |
| `frog fmt` | Not available yet: Froglet has no formatter, and frog will reuse the language server's. |
| `frog add <package>[@range]…` | Adds or replaces `dependency` lines, then installs. Without a range: `^<latest version>`. The manifest edit is rolled back if the install fails. |
| `frog remove <package>…` | Removes the lines, then installs (which prunes what is no longer needed). |
| `frog install [--frozen]` | Makes `frog.lock` and `.frog/packages` match the manifest. A matching lock is used as is, without contacting the registry when the cache has the archives. Otherwise resolution prefers the locked versions that still fit. `--frozen` fails instead of changing the lock (for CI). |
| `frog update [package…]` | Re-resolves everything, or only the named packages, to the newest versions the ranges allow. |
| `frog list` | The dependency tree from the lock, flagging packages that are not unpacked. |
| `frog search <text>` | Searches names, keywords and descriptions (case- and accent-insensitive). |
| `frog publish [--dry-run] [--token <token>]` | Checks that `<name>.flet` compiles, packs the project, publishes. Warns about a missing `froglet`, `description`, `license` or declared native file. |
| `frog run [file.flet] [--vm\|--il\|--native] [--entry F] [--port N] [--invoke E [--arg V]…] [--max-instructions N]` | Runs a file — inside a project or not — or, without a file, the project's `startup` line, else its `main.flet`. In a project, installs dependencies first if needed. See [Running programs](#running-programs). |
| `frog registry serve [--root D] [--port 4873] [--host H] [--token T]` | Serves a folder registry over HTTP. |
| `frog help [command]`, `frog --version` | Help. |

Global options: `--registry <url|folder>`, `--token <token>` (or `FROG_TOKEN`), `--plain` / `--no-color`.
Exit codes: `0` success, `1` failure (a compile error, a failing test, an unknown code), `2` runtime error in
`frog run`, `64` wrong usage.

### Running programs

`frog run hello.flet` works anywhere: a file no manifest governs compiles with the standard library and no
dependencies; a file inside a project uses that project (found from the file, not from the current folder)
and gets its dependencies installed first. `--help` only shows help when it is passed.

| Tier | What runs | Notes |
|------|-----------|-------|
| `--vm` (default) | the bytecode virtual machine | runs every Froglet program |
| `--il` | the typed IL tier, JIT-compiled by .NET | refuses what it cannot type; runs the top-level code, then the entry function (`--entry` or the `startup … function` line) and prints its result, as the VM does |
| `--native` | the C backend: emitted C built by `$CC`, else clang, gcc or cc, cached in `~/.frog/cache/native/<hash>` | runs the top-level code, then a parameterless entry function (`main`, `--entry`, or the `startup … function` line) and prints its result; strings, `print`, maps, classes, the collections and the §13 globals are native |

When a tier refuses a program, frog says why — for the native tier the headline is the backend's own code and message
(`FLETC1513: …`), where it stopped, and the `frog explain` to run — and, on a
terminal, offers to run it on the VM instead (`[Y/n]`); elsewhere it prints the `--vm` command and exits 1.
An entry function's result (`--entry`, `startup … function`) is printed on every tier, so the tiers can be
compared directly. A program that starts an `http` server keeps serving until Ctrl+C or SIGTERM, `--port` imposes
the port of every server it starts (`0` picks a free one), and `--invoke e --arg v` dispatches events after
initialization on the VM and the IL tier. A command-line run has no instruction budget unless `--max-instructions` sets one; the
host's native-library opt-in is on, so `extern` works for libraries a project lists with `native`, and the
files installed packages ship for the current platform are mapped to their logical names.

**Which registry.** `--registry`, else `FROG_REGISTRY`, else the manifest's `registry` line, else the local folder
`~/.frog/registry` (`$FROG_HOME/registry`), which works offline and makes `publish` → `add` work across the
projects of one machine out of the box.

**What an install does.** Resolve if needed → fetch each missing archive (cache first, else registry) →
verify its SHA-256 against the lock (a mismatch aborts, nothing is unpacked) → unpack each into
`.frog/packages/<name>` through a temporary folder → check the unpacked manifest declares the expected name and
version → remove packages no longer in the graph → write `state.json`, then `frog.lock` last.

## Resolution

`FrogResolver` picks one version per package so that every range in the graph holds — a depth-first search
with backtracking. Packages are decided in ordinal name order and candidates are tried newest first, with the
locked version (when updating is not requested) tried before all others; yanked versions are only kept when
locked; versions needing a newer Froglet are skipped. A shared dependency (a diamond) gets one version
satisfying every requirer. The result depends only on the registry content and the inputs.

When nothing fits, the deepest dead end is explained with every clashing requirement and who made it:

```text
No version of 'c' satisfies all of these at once:
  • c ^1.0.0   ← required by a 1.0.0
  • c ^2.0.0   ← required by b 1.0.0
  Published versions: 1.5.0, 2.1.0
→ Relax one of the ranges in froglet.fletproj, or update the package that imposes it.
```

The other failures are an unknown package and versions requiring a newer Froglet.

## Registries

Two interchangeable kinds implement `IFrogRegistry`:

**A folder** (`FrogFolderRegistry`) — for offline work, tests and the default user registry:

```text
<root>/packages/<name>/index.json         every published version, with dependencies and integrity
<root>/packages/<name>/<version>.zip      the archives
```

**HTTP** (`FrogHttpRegistry`, served by `frog registry serve` / `FrogRegistryServer`), protocol v1 relative
to the base URL:

| Request | Response |
|---------|----------|
| `GET  v1/packages/{name}` | the package index (JSON), 404 if unknown |
| `GET  v1/packages/{name}/{version}.zip` | the archive |
| `GET  v1/search?q={text}` | an array of `{name, version, description, keywords, versionCount}` |
| `PUT  v1/packages` | publish; body = archive; `Authorization: Bearer <token>` when the server has one; 201, 401, 409 (already published), 400 |
| `GET  /` | a plain-text page listing the packages |

Errors are `{"error": "…"}` with a message shown to the user as is. The index carries the dependency
ranges, so resolution never downloads an archive. The server stores its packages as a folder registry: back
up the folder, put a reverse proxy in front for TLS. It has no dependency beyond the base class library.

A package index entry:

```json
{
  "version": "1.0.0",
  "integrity": "sha256:…",
  "dependencies": { "text": "^0.1.0" },
  "froglet": "0.1",
  "description": "Write simple JSON objects from Froglet",
  "license": "MIT",
  "keywords": ["json", "format"],
  "nativePlatforms": ["linux-x64", "osx-arm64"],
  "size": 847,
  "publishedAt": "2026-11-20T17:16:55+00:00",
  "yanked": false
}
```

**Publishing rules.** The registry reads the manifest inside the archive (the same validation as the
compiler), so a folder and a server accept exactly the same archives. Published versions are immutable. The
archive is a zip of the project folder with `froglet.fletproj` at its root, packed deterministically (sorted
entries, fixed timestamps), without `.frog/`, `.git/`, `bin/`, `obj/`, `frog.lock`, dot-files or nested
`.zip` files. The package must expose its namespace (`<name>.flet` or a `<name>/` folder).

**Trust.** Integrity hashes detect any change relative to a lock or a registry index; they are not publisher
signatures. Extraction rejects absolute or escaping paths, duplicates and oversized archives (50 MiB packed,
200 MiB unpacked, 10 000 entries). Packages carry Froglet source and declared native files only; nothing is
executed at install time.

## Output

Frogs, and a Frogger-like progress river on an interactive terminal: during resolution,
download and installation a frog hops from log to log across a river, one log per slice of progress (crossed
logs fade, the current one warms up), and lands on the far bank when the work is done; it only appears when
the work lasts more than a moment. A happy frog summarises success; a sad one explains a failure with a hint.

When the output is not a terminal, or under `NO_COLOR`, `CI` (and GitHub/GitLab/Azure/Buildkite markers),
`TERM=dumb` or `--plain`, the output is plain stable text: one line per stage, no colour, no drawing, errors
prefixed with `error:` on standard error; progress lines go to standard error too.

## Code map

| Piece | Where |
|-------|-------|
| Manifest lines, ranges, lockfile, installed-package view | `Froglet/ProjectSystem/` (`FletPackageMetadata*`, `FletVersionRange`, `FletDependencyLock`, `FletInstalledPackages`) |
| Import resolution through packages | `Froglet/Compilation/SourceModuleGraph.cs` (`TryLocateModule`) |
| Resolver, registries, server, archive, installer, publisher | `Froglet.Packages/` |
| Templates, test runner, diagnostic explanations | `Froglet.Packages/FrogTemplates.cs`, `FrogTestRunner.cs`, `FrogDiagnosticCatalog.cs` |
| The CLI | `Tools/FrogCli/` (assembly `frog`); standalone builds `Tools/FrogCli/publish.sh`, install `installer/frog/install.sh` and `install.ps1`; `Tools/FrogletCli` forwards to it |
| Tests | `Tests/Froglet.Tests/FrogPackageResolverTests.cs`, `FrogPackageEndToEndTests.cs`, `FrogTemplateTests.cs`, `FrogTestRunnerTests.cs`, `FrogDiagnosticCatalogTests.cs` |
| Sample | `Examples/FrogPackages/` |
