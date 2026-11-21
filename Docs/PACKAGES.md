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
capabilities net                      # what this package's code reaches: net fs process env ffi
upstream    https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0   # repackaged code only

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
| `capabilities` | `net` `fs` `process` `env` `ffi` | what the package's own code may reach; none without the line. See [Supply-chain defences](#supply-chain-defences). `FLET1519` |
| `upstream` | `<source-url> <version>` | where repackaged code comes from (an http(s), git or ssh URL, and the upstream version); repeatable. Required by registries for a package that ships native binaries or C/C++/Rust sources. `FLET1520` |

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
> declarative syntax extensions — and are unaffected by library packages. They are bounded data: 256 KB at most,
> strict names, no core keyword, and an expansion budget for lowering (`FLET1740`–`FLET1746`, see
> [`Docs/froglet/security.md`](froglet/security.md)).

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
  version it declared, the exact version each of its dependencies resolved to, and — only when there is one —
  `capabilities`, what the project granted the package's code (`["net"]`). A lock without that field, such as one
  written before capabilities existed, grants nothing; `frog install` asks before granting
  ([Supply-chain defences](#supply-chain-defences)).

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
| `FLET1736` | a package's code reaches a host module or an `extern` beyond its `capabilities` (also a project that declares the line, and every library at `frog publish`) |
| `FLET1737` | an installed package declares a capability `frog.lock` does not grant it |
| `FLET1738` | a package's path include (`include "../x.flet"`) leaves the package folder |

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
| `frog add <package>[@range]… [--allow-new]` | Adds or replaces `dependency` lines, then installs. Without a range: `^<latest version>` — the latest outside the cooldown. Grants the packages it brings in the capabilities they declare, and prints them. The manifest edit is rolled back if the install fails. |
| `frog remove <package>…` | Removes the lines, then installs (which prunes what is no longer needed). |
| `frog install [--frozen] [--allow-capability C]… [--allow-new]` | Makes `frog.lock` and `.frog/packages` match the manifest. A matching lock is used as is, without contacting the registry when the cache has the archives. Otherwise resolution prefers the locked versions that still fit. `--frozen` fails instead of changing the lock (for CI). A package that would hold a capability the lock does not grant is refused unless allowed. |
| `frog update [package[@version]…] [--allow-capability C]… [--allow-new]` | Re-resolves everything, or only the named packages, to the newest versions the ranges allow and the cooldown lets through; `json@1.4.0` takes that exact version. Refuses a version that declares a capability not granted before, unless allowed; reports packages that changed hands or add `extern` functions. |
| `frog list` | The dependency tree from the lock, with each package's granted capabilities (`json 1.2.0 [net]`), flagging packages that are not unpacked. |
| `frog search <text>` | Searches names, keywords and descriptions (case- and accent-insensitive). |
| `frog publish [--dry-run] [--token <token>]` | Checks that `<name>.flet` compiles, packs the project, publishes. Warns about a missing `froglet`, `description`, `license` or declared native file. |
| `frog run [file.flet] [--vm\|--il\|--native] [--entry F] [--port N] [--invoke E [--arg V]…] [--max-instructions N]` | Runs a file — inside a project or not — or, without a file, the project's `startup` line, else its `main.flet`. In a project, installs dependencies first if needed. See [Running programs](#running-programs). |
| `frog registry serve [--root D] [--port 4873] [--host H] [--token T]` | Serves a folder registry over HTTP. |
| `frog registry token add <owner> \| list \| remove <owner> [--root D]` | Publish tokens of a served registry: shown once, stored as SHA-256 in `<root>/tokens.json`. |
| `frog help [command]`, `frog --version` | Help. |

Global options: `--registry <url|folder>`, `--token <token>` (or `FROG_TOKEN`), `--plain` / `--no-color`,
`--allow-capability <net|fs|process|env|ffi>` (repeatable, or comma-separated), `--allow-new`.
Exit codes: `0` success, `1` failure (a compile error, a failing test, an unknown code), `2` runtime error in
`frog run`, `64` wrong usage.

### Running programs

`frog run hello.flet` works anywhere: a file no manifest governs compiles with the standard library and no
dependencies; a file inside a project uses that project (found from the file, not from the current folder)
and gets its dependencies installed first. `--help` only shows help when it is passed.

| Tier | What runs | Notes |
|------|-----------|-------|
| `--vm` (default) | the bytecode virtual machine | runs every Froglet program |
| `--il` | the typed IL tier, JIT-compiled by .NET | refuses what it cannot type; cannot yet start on a `startup … function` |
| `--native` | the C backend: emitted C built by `$CC`, else clang, gcc or cc, cached in `~/.frog/cache/native/<hash>` | starts from a parameterless function (`main`, `--entry`, or the `startup … function` line) and prints its result; the backend has no strings yet, so `print` programs are refused |

When a tier refuses a program, frog says why (with the backend's reason code as a detail) and, on a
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
verify its SHA-256 against the lock (a mismatch aborts, nothing is unpacked) → read each archive's declared
capabilities, check them against the index and the lock's grant, refuse or ask about anything new → unpack each into
`.frog/packages/<name>` through a temporary folder → check the unpacked manifest declares the expected name and
version → remove packages no longer in the graph → write `state.json`, then `frog.lock` last. No step runs code.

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
| `PUT  v1/packages` | publish; body = archive; `Authorization: Bearer <token>` when the server has one; 201, 400 (invalid archive or manifest), 401 (token), 403 (name owned by someone else, or confusable with someone else's), 409 (already published), 413, 429 (too many attempts; `Retry-After`) |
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
  "yanked": false,
  "capabilities": ["net"],
  "publisher": "alice",
  "upstream": [{ "url": "https://sqlite.org/2024/sqlite-amalgamation-3460000.zip", "version": "3.46.0" }]
}
```

`capabilities` and `upstream` come from the archive's manifest (frog checks the archive agrees before installing);
`publishedAt` and `publisher` are stamped by the registry, never read from the archive. The fields after `yanked`
are optional, and the index itself may carry `"owners": ["alice"]`: older indexes read unchanged. An index frog
cannot use — a version that is not SemVer, an integrity that is not a SHA-256, a missing list — is refused with a
message, never a crash.

**Publishing rules.** The registry reads the manifest inside the archive (the same validation as the
compiler), so a folder and a server accept exactly the same archives — and `frog publish` checks the same rules
first (`FrogPublishRules`), so nothing is sent that would be refused. Published versions are immutable. Every
package states a `license`. Repackaged code — a package declaring a native library file, or shipping `.c`, `.h`,
`.cc`, `.cpp`, `.hpp`, `.m`, `.mm`, `.rs`, `.dylib`, `.so`, `.dll`, `.a`, `.lib`, `.o`, `.obj` or `.wasm` files — also
declares its `upstream`, and a package with an `upstream` carries the upstream's license file at its root (`LICENSE`,
`LICENCE`, `COPYING`, `UNLICENSE`, any extension). The
archive is a zip of the project folder with `froglet.fletproj` at its root, packed deterministically (sorted
entries, fixed timestamps), without `.frog/`, `.git/`, `bin/`, `obj/`, `frog.lock`, dot-files or nested
`.zip` files. The package must expose its namespace (`<name>.flet` or a `<name>/` folder).

**Trust.** Integrity hashes detect any change relative to a lock or a registry index; they are not publisher
signatures. Extraction rejects absolute or escaping paths, duplicates, entries that lie about their size and
oversized archives (50 MiB packed, 200 MiB unpacked, 10 000 entries), and writes plain files without execute
permission. Packages carry Froglet source and declared native files only; nothing is executed at install time. The
rest of the defences — capabilities, the cooldown, owners and tokens — are the next chapter.

## Supply-chain defences

The threat: a maintainer's account is taken over, and a booby-trapped version of a package everyone uses is
published. frog's answer, decided in `LILLYFRAME_PLAN.md` §7d after an outside review (2026-11-21), is that such a
version can neither reach more than the package always could without the project saying yes, nor be picked up in
the first day, nor run anything while it installs — and that publishing makes the attack harder to begin with.
None of it asks anything of a project whose packages stay as they are.

### Capabilities

A library package declares what its own code reaches outside the program, and nothing else is reachable:

| Capability | What needs it |
|------------|---------------|
| `net` | including or importing a host module that declares `net`: `http` today; `std.net`, `std.tls` and a `fetch` client when they exist |
| `fs` | a module declaring `fs` (a future `std.fs`) |
| `process` | a module declaring `process` (a future `std.process`) |
| `env` | a module declaring `env` (environment variables) |
| `ffi` | any `extern "library" fun …` declaration — native code can do everything the others guard, so it is its own capability |

`std` and `std.sync` need none: computation, collections, text and `print`. The module states its own capability
(`FletModuleInfo.Capability`): `HttpFletModule` declares `net`. A host module that reaches the network, files,
processes or the environment must declare one, or packages reach it unchecked; a test lists every module of the
Froglet assembly with its expected capability, so a new one fails until someone classifies it.

```text
# the package's froglet.fletproj
name         weather
version      1.2.0
license      MIT
capabilities net
```

**The grant lives in `frog.lock`.** `frog add weather` grants what `weather` and the packages it brings in declare,
and prints it (`granted: weather 1.2.0 may use net (network access: servers, sockets, HTTP)`); the lock records it
per package (`"capabilities": ["net"]`) and is committed with the project, so a grant shows up in review like any
other change. Nothing has to be written in `froglet.fletproj`, and transitive packages are covered without a line
each. The grant follows the version: when a new version declares less, the lock shrinks with it, so a capability
dropped and asked for again is asked about again.

**The compiler enforces it**, on every tier and in every tool that compiles (frog run, check, test, the language
server), because everything goes through the module graph:

* `FLET1736` — a package's module reaches, through `include http`, `import http.{…}`, `import http.f`,
  `include http as web`, its manifest's `include http` line, a host-generated module that itself reaches it, or an
  `extern`, a capability its manifest does not declare;
* `FLET1737` — a package declares a capability the lock does not grant it (an old lock, a hand edit): run
  `frog install`, which asks;
* `FLET1738` — a package's path include leaves its folder (`include "../../.env" as secrets`), which would read the
  project's files or launder another package's code;
* `FLET1851` — a package's `extern` binds a library its own manifest does not list with `native`. The project's
  consent to native code is the `ffi` grant; it no longer repeats the package's `native` lines.

A project's own code is unrestricted, unless its manifest has a `capabilities` line — then it is held to it too —
and `frog publish` compiles a library exactly as its users will (`FletCompilation.CompileAsPackage`): no
`capabilities` line means none, so a library that reaches more than it declares is never published.

**Why compile time is enough, and what was checked.** Froglet has no reflection, no `eval`, no dynamic import and no
way to name a module in a string, so what a module can reach is written in its declarations. The holes examined:

* *Globally exposed modules.* A host may expose a module's functions without `include` (std is). In a project-governed
  build, which every build with packages is, the compiler refuses host functions that were not included or imported
  (`EnforceAutoIncludes`), so a package cannot reach a global `net` module without a declaration the check sees.
* *Host-generated modules* (`IFletGeneratedModuleProvider`) are host code compiled without a package. A package
  importing one is charged with everything that module reaches, transitively.
* *Path includes* could read the project's files or another package's; they are confined to the package (`FLET1738`).
* *Another package's API.* Package A may call package B, and B may use `net` if the project granted B `net`. That is
  B's grant, not A's: each package is held to its own. A confused-deputy B is a property of B, visible in the lock.
* *Values handed over.* A package that receives an `HttpServer` (or a callback) from the project can use it: the
  project decided to hand it over. Dynamic member calls on `Any` only reach values already held.
* *Native events.* Handling one (`on …`) is only allowed in the entry module, never in a package, and Froglet code
  never emits one (`FLET1265`: only its host module does).
* *A host module that declares nothing* is pure for this check; that is why modules must declare, and why the guard
  test exists. Hosts outside the Froglet assembly (Core, the Studio, the playground) classify their own modules.
* *The language server* builds its host from `.fleti` contracts, which carry no capability yet: the editor does not
  underline FLET1736 in a package's code; `frog check` and every build do.

### Escalation is visible and refused

`frog update`, and `frog install` when the lock is missing or the manifest gained a dependency by hand, refuse any
package that would hold a capability the lock does not grant it — and say which:

```text
error: New capabilities need your approval
  A package would reach more than frog.lock grants it:
    • weather 1.2.0 → 1.3.0 now wants ffi (native code through extern, which can do anything the program can)
  frog never grants a capability silently: a version that suddenly wants more is how a taken-over package
  starts. Only 'frog add' grants without asking, and it prints what it grants.
  → If you trust it, run the same command again with --allow-capability ffi.
```

On a terminal frog asks instead (`Grant it? [y/N]`, no by default). Nothing is unpacked and the lock is unchanged
until the answer is yes. The install also says, without blocking, when a package changed hands (its new version was
published by another owner than the previous one) and when a new version binds `extern` functions the old one did
not (`extern c.system`) — read from both versions' sources with the parser, nothing compiled or run.

### The cooldown

A range never picks a version published less than **24 hours** ago, so that a version published from a hijacked
account has a day to be noticed and yanked before projects pick it up. Exempt: a version already in `frog.lock`
(even while updating), a version named exactly (`frog add json@1.4.0`, `frog update json@1.4.0`, or an exact range
`dependency json 1.4.0`), and everything with `--allow-new`. `frog add json` starts from the newest version outside
the cooldown and says which newer one it passed over; `frog update` lists what it held back and for how long; a
range only young versions satisfy is explained (`FrogConflictKind.TooNew`) with the command that takes one now.

The publish time is stamped by the registry (`publishedAt`), never by the publisher. The cooldown applies to
registries reached over HTTP; a folder registry holds files someone with access to this disk put there — on the
default one, your own `frog publish` — so it is not held back, and publishing a library to use it in your next
project stays immediate. An index entry without `publishedAt` (an older registry) counts as old.

### Installing runs no code

There are no install scripts and no build step, and there will not be: an install is hashing, unzipping into plain
files and parsing manifests. Unknown manifest lines (`postinstall …`) are skipped, files are written without execute
permission whatever the archive says, and `.flet` files are only parsed. Two tests hold this: one installs an
archive carrying shell scripts, an executable and `postinstall`/`preinstall`/`build` lines and checks nothing ran and
nothing is executable; the other reads `Froglet.Packages`' metadata and finds no reference to `Process`,
`ProcessStartInfo`, `NativeLibrary`, `AssemblyLoadContext`, `Assembly.Load*` and no P/Invoke.

### The registry

* **Tokens are stored hashed.** `frog registry token add alice` prints a token once (`frog_…`, 256 random bits) and
  stores only its SHA-256, with its owner, in `<root>/tokens.json` (mode 600); `list` and `remove alice` manage them,
  and the running server picks changes up at once. A presented token is hashed and compared with every stored hash
  in constant time. `--token` still works as one shared, anonymous token, hashed as soon as the server starts.
* **Owners.** A token's owner owns the names it publishes first (the index records `owners`); only owners publish
  later versions (403). Anonymous publishers — an open registry, the shared `--token`, a folder — are one owner:
  anyone can publish there anyway, so ownership means nothing more.
* **Typosquatting.** A new name confusable with someone else's package is refused (403): equal once `_` is dropped
  and `0`/`1` read as `o`/`l` (`my_json`, `js0n`); two adjacent letters swapped, one added, dropped or doubled when the
  longer name has four characters or more (`jsno`, `jsonn`, `jsn`); one letter replaced when both have five or more
  (`colprs`). Shorter substitutions are how distinct words differ (`path`, `math`) and stay allowed.
* **Rate limit.** Each client address may attempt 10 publishes a minute, counted before the token is checked, so
  tokens cannot be guessed at speed (429 with `Retry-After`). Behind a reverse proxy every client has the proxy's
  address: limit there too.
* **License and upstream** — the publishing rules above, enforced on the archive received.

### Decisions (2026-11-21)

* *Where the grant lives:* `frog.lock`, not `froglet.fletproj`. The lock is written by frog, committed, reviewed in
  diffs, and covers transitive packages without a line per package; the manifest stays what the user writes.
* *Only `frog add` grants without asking*, because the user just named the package and the grant is printed.
  Installing without a lock, or after a hand-added dependency, asks — a fresh clone without its lock has approved
  nothing.
* *`--allow-capability` is per capability, for the whole command*, not per package: the refusal names the packages,
  and the command is run again knowingly. A per-package form can come later if needed.
* *Coarse capabilities, one per module.* `http` is `net` even for `escapeHtml`; a module mixing two should be split.
* *The cooldown applies to HTTP registries only* (folder registries are the user's own disk), and locked versions
  are always exempt.
* *Repackaged code* is recognised by what the archive carries (native library declarations, C/C++/Rust sources,
  binaries), not by a flag the publisher could omit.
* *Anonymous publishers are one owner*: ownership and typosquatting protection need tokens, and are complete there.
* *Later:* trusted publishing from CI (OIDC) with a provenance link shown by `frog add`; a command to manage owners
  (today an administrator edits `owners` in `index.json`); capability information in `.fleti` contracts for the
  language server; per-package `--allow-capability name:cap`.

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
| Capabilities: names, manifest line, lock grant, compiler check | `Froglet/ProjectSystem/FletCapabilities.cs`, `FletPackageMetadataBuilder.cs`, `FletDependencyLock.cs`, `FletInstalledPackages.cs`; `Froglet/Compilation/SourceModuleGraph.cs` (`CheckCapabilities`) |
| Cooldown, escalation, publish rules, tokens, rate limit, extern scan | `FrogResolver.cs` (`FrogCooldown`), `FrogInstaller.cs` (`GrantCapabilities`), `FrogPublishRules.cs` (`FrogNames`), `FrogRegistryTokens.cs` (`FrogRateLimiter`), `FrogSourceScan.cs` |
| Templates, test runner, diagnostic explanations | `Froglet.Packages/FrogTemplates.cs`, `FrogTestRunner.cs`, `FrogDiagnosticCatalog.cs` |
| The CLI | `Tools/FrogCli/` (assembly `frog`); standalone builds `Tools/FrogCli/publish.sh`, install `installer/frog/install.sh` and `install.ps1`; `Tools/FrogletCli` forwards to it |
| Tests | `Tests/Froglet.Tests/FrogPackageResolverTests.cs`, `FrogPackageEndToEndTests.cs`, `FrogSupplyChainTests.cs` (capabilities, cooldown, escalation, publishing rules, tokens, no code at install, seeded random input), `FrogTemplateTests.cs`, `FrogTestRunnerTests.cs`, `FrogDiagnosticCatalogTests.cs`; the real `frog` end to end: `Tests/Froglet.Mcp.Tests/FrogSupplyChainCliTests.cs` |
| Sample | `Examples/FrogPackages/` |
