# The project manifest: `project.pad`

Status: design of 2026-12-05 (decision « le manifeste d'un projet Froglet devient un bloc en syntaxe Froglet »,
`DECISIONS.md`), implemented on branch `feat/manifest-froglet-block`. It replaces the line format of
`FROGLET_SPEC.md` §15.1, §15.1.1, §15.1.2 and §15.4 as the way a manifest is **written**; what each setting means
does not change. The file is named `project.pad` (decision of 2026-12-05, `DECISIONS.md`); `froglet.fletproj`, its
former name, is read during the transition (§5).

```froglet
// project.pad
project ecs {
    version     = "0.1.0"
    froglet     = "0.1"
    description = "An entity-component-system in pure Froglet"
    dependencies { json = "^1.2.0" }
    forbid net, process
}
```

## 1. Principles

1. **Static package settings.** The block holds literals (strings, numbers, booleans, names), lists of literals and nested
   blocks. The self-hosted CLI also supports a bounded choice of the project's startup file (§2.1). Dependencies,
   capabilities and installation settings stay literal. Reading a manifest never runs arbitrary package code.
2. **Froglet's tokens.** The file is read by the Froglet lexer (`Froglet.Lexing.Lexer`): the same strings and
   escapes, the same `//` and `/* */` comments, the same numbers. Every node keeps its exact span, so a diagnostic
   points at the value that is wrong, not at the whole line.
3. **One meaning, two spellings during the transition.** Both formats are lowered to one list of *entries* (a keyword
   and its arguments, each argument with its own span); the existing checks run on those entries. So `forbid`, the
   platform settings, host directives and every future setting are checked once, whatever the file's format.
4. **Its own name: `project.pad`.** Not `.flet`, so that nobody takes the manifest for code of the program;
   a `.pad` file is never a source module, for the compiler or the language server. The name is written once,
   `FletProjectManifest.DefaultFileName` (the editors' registry, `Editors/Languages/froglet-project/language.json`
   and `Editors/Language/froglet-language.json`, repeats it; a test holds them equal). The format is told apart by
   content (§5), not by the name.

## 2. Grammar

```ebnf
manifest   = { trivia }, project, { trivia } ;
project    = ( "project", [ name ] | "pack", name ), "{", entries, "}" ;   (* "pack": Docs/PACKAGES.md, "Packs" *)
entries    = { separator }, [ entry, { separator, { separator }, entry } ], { separator } ;
separator  = NEWLINE | ";" | "," ;
entry      = key, ( "=", value                         (* property  *)
                  | { argument }, "{", entries, "}"     (* block     *)
                  | argument, { [","], argument }       (* statement *)
                  | (* nothing *) ) ;                   (* statement without arguments *)
value      = STRING | NUMBER | "true" | "false" | name | list ;
list       = "[", { NEWLINE }, [ value, { (","|NEWLINE), { NEWLINE }, value }, [","] ], { NEWLINE }, "]" ;
argument   = STRING | NUMBER | name ;
key        = name | STRING ;
name       = WORD, { ("-" | "." ), WORD } ;   (* written without spaces: osx-arm64, core.ecs, local-network *)
WORD       = an identifier or a keyword token of the Froglet lexer, or a NUMBER token (inside a name only) ;
```

- `STRING` is a Froglet string literal without interpolation. `NUMBER` is a Froglet number (integer or decimal).
- A **name** is a run of words joined by `-` or `.` with no space in between (`osx-arm64`, `core.ecs`,
  `local-network`, `_ipp`): the joins are checked by position, so `osx - arm64` is not a name.
- Inside a **statement**, arguments run to the end of the line, `;` or `}`; a comma between two arguments is allowed
  and reads as a list (`forbid net, process`). Between entries, a newline, `;` or `,` separates
  (`{ url = "…", sha256 = "…" }`).
- In the self-hosted compiler's `languages` block only, keys before `=` may share a reader:
  `languages { "*.temp", degrees = "temperatures.fgram", "old/**/*.temp" = "old.fgram" }`.
  See [Files, aliases and embedded languages](MODULAR.md#files-aliases-and-embedded-languages) for precedence.
- Comments and blank lines may appear anywhere a token may; text after the closing `}` other than comments is an
  error.
- Versions, ranges, paths and URLs are **strings** (`"0.1.0"`, `"^1.2.0"`, `"csrc"`). An unquoted `1.2.0` is
  `FLET1524` with the quoted form as its fix.
- **Names are words, text is strings**: enumerations and identifiers are written bare (`edition = strict`,
  `forbid net`), free text and paths in quotes.

**Limits** (a manifest is untrusted input on the registry; failing closed, `FLET1525`): 1 MiB of text, blocks nested
8 deep, 10 000 entries, 4 096 elements in a list, 64 KiB in a string. The lexer's own errors (`FLET1001`–`FLET1007`)
are reported as they are.

### 2.1 Startup expressions (self-hosted CLI)

```text
project choices {
    include std
    include ".env" using interop.env as env
    include "build.json" using interop.json as build
    const mode = env.MODE ?? "dev"
    startup = if (mode == "prod") build.release else build.dev
}
```

With `{"dev":"dev.flet","release":"release.flet"}` in `build.json` and `MODE=prod`
in `.env`, `FROG_PAD_ROOT="$PWD" frog run` starts `release.flet`. A missing `MODE`
selects `dev.flet`. The input file itself must exist. No `.env` is read implicitly.
The [working example](../Examples/modular/manifest) moves the decision into a function
using `include "policy.flet" as policy` and `startup = policy.entry(mode, build.dev, build.release)`.
Both data and policy bindings also accept `import`, for example `import ".env" using interop.env as env`
and `import "policy.flet" as policy`. The two spellings share one set of names, permissions and limits.
The separate `include std` declaration stays unchanged.

The object readers are `interop.env`, `interop.ini`, `interop.json`, `interop.toml`
and `interop.yaml`. They use the same data formats as module imports. Use quoted
keys for names containing punctuation and zero-based integer indices for nested
arrays. Missing keys and out-of-range indices yield `null`; using an index on an
object or a key on a list is an error. For example, with
`{"entry-points":[{"file":"dev.flet"},{"file":"release.flet"}]}` in `build.json`:

```text
project choices {
    include std
    import "build.json" using interop.json as build
    startup = build["entry-points"][1].file
}
```

Files named `.env`, `.env.*` or `*.env` retain the environment path restriction
even when another reader can parse their contents. Manifest inputs reject duplicate
keys, including TOML assignments that ordinary TOML modules resolve to the last value.

Bindings are local to the top level of a `project` block, declared before use. Values
include strings, booleans, `null` and properties of objects. `==` and `!=` compare scalar
kinds and spellings; `??` evaluates its right side only for null or a missing key.
`if (condition) yes else no` requires a Boolean and evaluates one arm. Parentheses
group expressions. `startup` must select a relative `.flet` path. Environment values
may select a branch; they cannot supply the path directly, even through a function.
Use public configuration: decisions and the selected filename may be observable.

An imported policy contains only `export fun` declarations, each taking up to 16
distinct `String` parameters and returning a `String` with a single `return` expression.
The expression reader handles this subset directly. Policies have no calls, loops,
global variables, filesystem or process access. Limits per manifest: 16 input bindings,
128 names, 32 levels of expression nesting and 8,192 expression and policy token steps.
Data readers reject duplicate keys. Input errors use `FLET1522` without quoting data.

File inputs require the host to set `FROG_PAD_ROOT` to the particular trusted project
directory. Input paths and computed startup paths reject absolute paths, parent
segments and Windows device names such as `NUL.json` and `COM1.flet` on every host.
The CLI disables build-record reuse for input reads to avoid storing raw inputs.
Syntax-only edits in `frog config` need no file grant.

Before opening a data or policy file on disk, the CLI checks each component below
the granted directory. It refuses symbolic links and Windows reparse points, even
when the target is inside the project. The grant trusts the root itself and its
parents. For a regular file, the CLI checks for at most 196,611 bytes before loading
it: 65,536 UTF-16 code units at up to three UTF-8 bytes each, plus a possible
three-byte byte order mark. The 65,536-unit limit still applies after decoding.

`std.fs` exposes neither link attributes nor file size. The CLI starts a system
helper only on a disk read that misses the snapshot, so an earlier failure leaves
later inputs untouched. On Unix it uses `/usr/bin/env -i`, `/bin/sh` and
`/usr/bin/find`; on Windows it uses Windows PowerShell under `%WINDIR%\System32`
and requires a drive path. If the check cannot run, the CLI refuses the input
with `FLET1522`. These checks apply to the CLI host. A standalone compiler host
must enforce its own filesystem boundary.

Review the project and keep it stable during the command. The check and the open
are separate: a concurrent replacement or growth can defeat the check. It does
not detect hard links or mount boundaries. A local Unix named pipe can still
block and has no advance size bound.

During `frog check`, `build`, `run` and `lower`, the first authorized read of each
data or policy path supplies the text for the rest of that command. A missing or
unreadable file stays unavailable for that command. Each binding still counts toward
the limits and checks the grant, even when two aliases name the same file. The next
command reads the files again. The snapshot lives only in memory. It covers inputs
as they are first read, so edits to different files are not an atomic update.
Snapshot keys use normalized paths. The manifest itself, the selected startup file
and ordinary source imports are outside this input check. `check --watch` releases
the initial snapshot before later checks. The debugger does not use a command's
snapshot.

`frog lsp` always checks manifest expressions for syntax only. It ignores `FROG_PAD_ROOT` for
these expressions and leaves computed startup selection to the CLI.

## 3. Where every setting goes

Keys are those of the line format, except where a group reads better as a block or a list. *Shape*: P property,
B block, S statement.

| Line format | Block format | Shape | Notes |
|---|---|---|---|
| `name ecs` | `project ecs {` | header | optional: `project {` for an application without a package name |
| (none) | `pack frogengine.gamekit {` | header | a pack: no code, its packages in `packages { owner.name = "^1.0.0" }`; block format only ([PACKAGES.md](PACKAGES.md#packs)) |
| `version 1.2.0` | `version = "1.2.0"` | P | |
| `froglet 0.1` | `froglet = "0.1"` | P | a number (`0.1`) is refused: `0.10` ≠ `0.1` |
| `description …`, `license …`, `repository …`, `homepage …` | `description = "…"` … | P | `homepage`: the package's web page when it is not its repository; frogpkg links both only when they are http(s) |
| `author A` (repeated) | `authors = ["A", "B"]` | P | |
| `keywords a b` | `keywords = ["a", "b"]` | P | |
| `registry <url>` | `registry = "<url>"` | P | |
| `registry work <url>` (repeated) | `registries { work = "<url or folder>" }` | B | named registries (PACKAGES.md, Private libraries); a name is lowercase, not `default` or `path`; one name and one address each; no login, password, query or fragment in an address |
| `sources src`, `site dist`, `public public` | `sources = "src"` … | P | the project's folders (FROGLET_SPEC.md §15.1.3) |
| `edition strict`, `edition 2026` | `edition = strict`, `edition = 2026`, `edition = [2026, strict]` | P | `gradual` or `strict`: the rule set; any other word: the dated edition, bare or quoted ([froglet/editions.md](froglet/editions.md)), read by the frog written in Froglet only (the C# frog refuses it, `FLET1509`); none: the base edition 2026; an unknown or retired one `FLET1509`, an older one still accepted a warning `FLET1509`, a second one `FLET1510`; `frog migrate` moves the project to the current one |
| `parallel off` | `parallel = off` | P | Run std.parallel sequentially. In this project std.cpuCount returns one even when FROGLET_THREADS is larger. The default `on` uses the environment and hardware. Explicit Worker.spawn is unaffected. Invalid or duplicate settings report FLET1533. |
| `gc-warning off` | `gc-warning = off` | P | The self-hosted `frog build` and `frog run` warn by default (`on`) when potentially cyclic allocations remain or the check of the ordinary native path is incomplete. `off` hides only that warning. The analysis and strict-mode errors remain enabled. `--gc-warning on` or `--gc-warning off` overrides this setting. Invalid or duplicate settings report FLET1534. |
| `gc-preallocate on` | `gc-preallocate = on` | P | `on` reserves the native collector's buffers at startup. The default `auto` can defer them for eligible standalone programs. The collector remains available in either case. `--gc-preallocate auto` or `--gc-preallocate on` takes precedence. Invalid or duplicate settings report FLET1535. See [Memory](froglet/memory.md). |
| `allocator mimalloc` | `allocator = mimalloc` | P | the allocator of native builds ([froglet/memory.md](froglet/memory.md)): `auto` without a line (mimalloc for a program built for Windows; the C library's `malloc` for a `frog build --lib` library and on other systems), `malloc` or `mimalloc`; `--malloc malloc|mimalloc` and `FROGLET_MIMALLOC=1|0` win over it; any other value, or a second line, `FLET1530`. A setting of the whole project, so a property, not a word under `native`, which authorizes C libraries |
| `hybrid llvm` | `hybrid = llvm` | P | hybrid mode for `frog run --native` ([froglet/hybrid.md](froglet/hybrid.md)): `off` (default), `on` (the copy-and-patch JIT), `llvm` (and the LLVM tier); `--hybrid` and `--llvm-jit` win over it; a piece missing on the machine (FletVm, FletLlvm) leaves a plain native build with one line on stderr; any other value, or a second line, `FLET1532` |
| `capabilities net fs` | `capabilities net, fs` | S | |
| `forbid net fs`, `forbid module m`, `forbid package p` | `forbid net, process`, `forbid module std.process`, `forbid package left_pad` | S | repeatable; enforced at `frog add`/`update`/`install` and by the compiler (Docs/PACKAGES.md, « Forbidding what nobody in the project may use »); `FLET1526`; no host may claim the word, a tolerant reader never skips it |
| `include std` | `include std, core` | S | repeatable |
| `feature core.ecs runtime native` | `features { core.ecs = [runtime, native] }` | B | `[]` = declarative only. `flint.results = [declarative]` needs no extension: a `Result` that nothing reads is an error (`FLINT1006`); `frog new` and `frog init` write it, and without it nothing is refused |
| `package ext/units` | `extensions = ["ext/units"]` | P | JSON language-extension packages |
| `syntax pool acme.units` | `syntax = [pool, acme.units]` | P | library syntaxes on in every file (FROGLET_SPEC.md §15.1, "Library syntax"): package, feature, library or keyword names, bare; `FLET1756`, `FLET1757` |
| `syntax.deny legacy` | `syntax.deny = [legacy]` | P | syntaxes refused in every file, even a required one; always wins; `FLET1758`, `FLET1759`; also the core shortcuts, `shortcuts` for all or `shortcuts.repeat`, `shortcuts.slice`, `shortcuts.range`, `shortcuts.bare-condition` (`if c {` without parentheses) one by one (FROGLET_SPEC.md §15.1, "Core shortcuts"): writing one is `FLET1759` naming the method or the parenthesized form to write, which `frog fix` writes where it is the same program |
| `api modules dreamnet dreamnet.api` | `api { modules = ["dreamnet", "dreamnet.api"] }` | B | a package's public modules: another package imports only these (`FLET1312`); a name is relative to the package or starts with it; without the block every module is public; `FLET1531`; FROGLET_SPEC.md §15.1.2 |
| `startup main.flet root` | `startup = "main.flet"` | P | |
| `startup s.flet function main` | `startup { file = "s.flet", function = main }` | B | `event = app.ready` for an event |
| `dependency json ^1.2.0` | `dependencies { json = "^1.2.0" }` | B | Git: `lib = "git+https://…@v1.0.0"` or `"git+ssh://git@host/path@v1.0.0"`; a key may be dotted (`frogengine.gpu = "^0.3"`, owner.name), read as one name |
| `dependency x ^1.0 registry work` | `x { version = "^1.0", registry = work }` | B, in `dependencies` | from that named registry only; `registry` names an entry of `registries` (`FLET1516`) |
| `dependency x path ../x` | `x { path = "../x" }` | B, in `dependencies` | a folder read in place; no `version` or `registry` beside it (`FLET1524`); a path with spaces has no line form |
| `dependency rust:regex 1.13`, `dependency rust:serde 1 features derive` | `"rust:regex" = "1.13"`, `"rust:serde" { version = "1", features = ["derive"] }` | B, in `dependencies` | a package of another language, `rust`, `python`, `java` (`maven` is read as it) or `csharp`, by the name its registry gives it, in the versions its own tool reads; `frog add rust regex` writes it, `frog.lock` pins it; `FLET1516`, `FLET1526` with `forbid ffi`, `FLET1749` in a pack; `Docs/froglet/foreign-packages.md` |
| `upstream <url> <version>` | `upstream { url = "<url>", version = "3.46.0" }` | B | repeatable |
| `command fmt main "Formats"` | `commands { fmt = main }`, `commands { fmt { function = check.main, description = "Formats" } }` | B | terminal commands: name → exported entry function; `FLET1527`; Docs/PACKAGES.md, « Command-line tools » |
| `sandbox fs cwd data`, `sandbox env NO_COLOR` | `sandbox { fs = [cwd, data], fs-read = [project], net = ["api.example.org:443"], env = ["NO_COLOR"] }` | B | narrows the commands' capabilities at run time; each key needs its capability; places `cwd`, `project`, `data`, `temp`, bare or quoted; `FLET1528` |
| `json-errors pond 1` | `json-errors { pond = 1, kind = "error" }` | B | the envelope of frog's own refusals of the commands when their arguments hold `--json`: one JSON line, these fields then `error`, `message`, `command`; names a letter then letters, digits, `_`, `-` (not `error`, `message`, `command`), values integers or strings, at most 8; `FLET1527`; Docs/PACKAGES.md, « Command-line tools » |
| `tool alice.fmt ^1.4` | `tools { alice.fmt = "^1.4" }` | B | tools the project runs with `frog x`, locked under `"tools"` in `frog.lock`; never also a dependency; `FLET1529` |
| `native m` | `native m, kernel32` | S | the C FFI authorization; a quoted path is allowed. A library of the project's own externs that is only named is looked for by its name when the program runs. A package's extern needs the next line, in the project that uses the package |
| `native lib <platform> <path>` | `native lib { osx-arm64 = "native/libx.dylib" }` | B | the library is that file and no other, for the project's externs and its packages': inside the project's folder, checked when building and once loaded (`FLET3102`, `FLET3103`) |
| `native lib <platform> <url> sha256:<hex>` | `native lib { win-x64 { url = "https://…", sha256 = "<hex>" } }` | B | |
| `native lib source <dir> a.c -DX=1` | `native lib { source = "dir", files = ["a.c"], defines = ["X=1"] }` | B | `files`, `defines` optional |
| `native lib cargo <dir>` | `native lib { cargo = "dir" }` | B | |
| `blackbox on hitch 50` | `blackbox { enabled = true, hitch = 50 }` | B | `hitch` in ms, optional |
| `platforms desktop mobile` | `platforms desktop, mobile` | S | |
| `targets vm native` | `targets vm, native` | S | where the project runs: `vm`, `il`, `native`, `web`, each once; `vm` without it. Read by tools (`frog new`, `frog config`); a build still takes its target from the command line |
| `capability camera "Why."` | `capability camera "Why."` | S | words exactly as §15.4.8: first string = reason, then options |
| `capability net localhost:8080` | `capability net "localhost:8080", "https://api.example.org"` | S | the run-time grants `net`, `fs`, `fs-read`, `env` (PACKAGES.md « What a running program may reach »): each value quoted, since `//` starts a comment; a bare variable name is allowed; no word grants everything |
| `app id dev.x.y` | `app { id = "dev.x.y", orientation = [portrait] }` | B | a repeatable key (`scheme`, `link`) takes a list: one setting per element |
| `ios min-os 26.0` | `ios { min-os = "26.0", devices = [phone, tablet] }` | B | same for `android`, `macos`, `windows`, `linux` |
| host word (`web route / index`) | `web route "/" index` or `web { target = x }` | S or B | see below |

**Lowering.** Each entry becomes the line it replaces: a property `k = v` → `k v`; a list spreads into words; a
property of a settings block (`app`, a platform, a host word) → `<owner> <key> <words…>`; a statement keeps its
words (a string stays quoted, so `capability`'s reason is still "the first quoted word"). The arguments carry the
spans of the tokens they come from.

**Host directives** (`IFletManifestDirectiveProvider`, e.g. FrogWeb's `web`): a provider still receives
`FletManifestDirective`s with their tokens. A statement `web route "/" index` gives the tokens `web route / index`; a
block `web { target = static }` gives one directive per property (`web target static`). `project` becomes a built-in
word no host may claim.

**`forbid`** is read by `FletProjectForbidsReader.ParseEntry` from the entry's words, in both formats, each wrong
name underlined on its own word. The fine grants are no new word: they stay the `capability net|fs|fs-read|env`
statements (the table above), read by `FletRuntimeGrants.FromManifest` from the same capability requests, in both
formats; its refusals (`FLET3006`) name the manifest the program came from and suggest the statement in that file's
form (quoted in `project.pad`, bare in `froglet.fletproj`).

## 4. Diagnostics

| Code | Severity | Meaning |
|---|---|---|
| `FLET1522` | error | malformed block: unexpected token, missing `}` or `=`, interpolation, a value that is not data |
| `FLET1523` | warning | an old manifest, read until its end of support: the line format, or the name `froglet.fletproj`, or both; the quick fix and `frog migrate` convert and rename it |
| `FLET1524` | error | a known key in the wrong shape (`dependencies = …`, `version = 1.2`), an unknown key in a nested block |
| `FLET1525` | error | a limit of §2 exceeded (also a pack's 64 packages) |
| `FLET1526` | error | a project folder (`sources`, `site`, `public`) that is not a relative folder inside the project, or one named twice |
| `FLET1749` | error | a pack holds what a pack cannot (code, native libraries, `forbid`, `dependencies`); a project has `packages { }` |

Every check of a setting keeps its code (`FLET1513` name, `FLET1516` dependency, `FLET4206` capability, `FLET1530`
allocator…), anchored at the value's span.

## 5. The transition

- **Telling the formats apart.** After comments (`#`, `//`, `/* */`) and blank lines, a file whose first word is
  `project` followed by a name or `{` is a block; a file of nothing but those (a byte order mark allowed) is an empty
  block, not converted (under the old name it is only renamed); anything else is the line format, whose first line may start with a byte
  order mark. `project` was never a valid first word of a line.
- **Finding the manifest.** In each folder, `project.pad` first, then `froglet.fletproj`; when both are there,
  `project.pad` is read, `froglet.fletproj`'s warning says it is not read (no quick fix), `frog migrate` refuses to
  choose and `frog publish` refuses to pack both. A package archive holds
  one of the two at its root (an archive packed before the rename keeps its old name and is read as it is).
- **Reading the line format, or the old name.** Unchanged, plus the warning `FLET1523` once per file (at its
  first directive, or at `project`). The language server offers the quick fix « Convert to the project block »,
  « Rename to project.pad » or both in one action (a `RenameFile` edit, offered only to an editor that can apply
  it), the text and the name `frog migrate` would write.
- **End of support: 2027-03-31** (proposed default, `QUESTIONS-OUVERTES.md`). From then on the line format is an
  error whose message names `frog migrate`; the reader stays in `frog migrate` itself.
- **Writers.** `frog new`, `frog init` and every template write the block. `frog add` / `frog remove` edit whichever
  format the file has, keeping comments and layout.
- **The registry** validates both formats in a published archive (`FletProjectManifest.ParsePackageManifest`); a
  registry running an older build refuses a block manifest, so the registry is deployed from the merged main before
  any package is published with one.

## 6. `frog migrate`

`frog migrate [folder] [--check] [--recursive]` rewrites an old manifest as a project block in `project.pad`: a
`froglet.fletproj` is renamed, the line format converted. It proves the result: the new text is parsed and must
give the **same manifest** (every setting, in the same order) as the old one, or nothing is written. `--check` writes
nothing and exits 1 when a file needs migrating. A folder holding both names is an error: `frog migrate` does not
guess which one the project means.

- Every comment is kept: a full-line `# text` becomes `// text` at the same place, a trailing `# text` becomes a
  trailing `// text` on the line that replaces it. Blank lines are kept.
- Comments above the first directive stay above `project`; the `name` line's own comment goes on the `project` line.
- Consecutive lines of one group (dependencies, one native library, one settings owner, features) become one block;
  comments between them move inside it. Lines of one group separated by another directive become two blocks, so
  nothing is reordered across a directive.
- The `=` of consecutive properties are aligned, as in the example above.
- A file already in the block format is left alone; an invalid line-format file is not converted (its errors are
  printed).

## 7. The model and who owns what

- **Syntax** (this branch): `FletManifestSyntax` (the parser and its tree), the line reader, the lowering to entries,
  `frog migrate`, `FrogManifestEditor`, the language server's manifest support, the editors' grammars.
- **Semantics**: `FletProjectManifest` and its parts (`FletPackageMetadata`, `FletProjectPlatforms`, …) keep their
  public API; each setting's owner keeps its checks. `forbid` and grants: session froglet-caps-mods.

## 8. Editor support

The language server analyses `project.pad` (and `froglet.fletproj`) itself: diagnostics with exact spans, completion of keys (by
position: top level, `dependencies`, a dependency's block (`version`, `registry`, `path`), `native <lib>`, `app`, a platform), of the registry names `registries` declares after `registry =`, of values with a fixed set (`edition`,
`capabilities`, `forbid`, platforms, capability names, settings choices), hover on keys (their meaning and the line
they replace), and the quick fix of §5. The VS Code grammar `froglet-project.tmLanguage.json` highlights both formats.
The editors register the language `froglet-project` for `project.pad`, any `*.pad` and `froglet.fletproj`, with the frog
icon of `.flet` files (VS Code, JetBrains, Neovim's filetype `fletproj`). The VS Code extension's own line-format
reader, from before the server read the manifest, now speaks only while the server is down and never on a project
block: it was the source of `FLET1501` on every line of a valid block.

## 9. Migration status (2026-12-05)

**This repository.** All 97 manifests are named `project.pad` (renamed with `git mv`, history kept).
`frog migrate --recursive` converted 89 of them to the block: the examples (`Examples/`, 21), the packages
(`Packages/`, 11), the conformance cases (55), the language server's fixture and the VS Code end-to-end fixture.
Every conversion was proved (same manifest before and after) and every comment kept. Eight conformance cases hold an
invalid manifest on purpose (`capability-bad-option`, `capability-missing-reason`, `manifest-empty-line`,
`manifest-second-line`, `manifest-unknown-names`, `settings-bad-value`, `settings-repeated-key`,
`settings-unknown-key`); `frog migrate` refuses an invalid file, so they stay in the line format until they are
rewritten as blocks with the same fault, before the end of support.

**Other repositories** (to convert and rename in their own commits, with `frog migrate --recursive` from a build of
this branch; the installers' project templates (session frog-installers) write `project.pad` too):

| Repository | Manifests | Note |
|---|---|---|
| FrogEngine-Csharp | `Examples/FrogWeb/froglet.fletproj`, `Examples/FrogWeb/event-site/…`, `Examples/Froglet/core/…`, `Examples/StudioProjects/{defilement-2d,monde-de-blocs,premier-jeu}/Scripts/…`, `LilyFrame.JsBridge/package/…`, `LilyFrame.WebView/package/…` | the Studio's and FrogWeb's host words (`web …`) become statements or blocks (§3); its C# host (`LilyModules.LoadProject`) reads `include lilyframe_*`: not checked here whether it reads through `FletProjectManifest` (then it follows) or by lines |
| frog-graph | `tadpole/Tadpole.Web/wwwroot/projects/{library,packages}/froglet.fletproj`, and an installed copy under `.frog/packages/text/` | the installed copy is a package's own manifest: convert it by reinstalling once the package is republished |
| lilyframe | none committed | its Rust host finds and reads `froglet.fletproj` itself, line by line (it must also look for `project.pad` first): `native/lilyframe-host/src/project.rs` (`blackbox`), `grants.rs` and `native/lilyframe-jsbridge/src/caps.rs` (`capability` lines), `native/froglight/src/main.rs` (`capability`, the optional modules). Those readers must learn the block (`blackbox { … }`, `include a, b`, `//` comments, indented statements) before a LilyFrame application converts its manifest; until then such projects keep the line format |
| frog-gpu, FrogEngine-CPP, EcoleAce, frog-docs, frog-memory, frog-site, frog-work | none | |
