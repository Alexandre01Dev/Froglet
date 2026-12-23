# Froglet and folders you did not write

Developers get compromised by cloning a repository and opening it in their editor: the editor, or an extension, runs
something the repository chose. Froglet's tooling is built so that this cannot happen. This page is the audit behind
that claim (Part H of `LILYFRAME_PLAN.md`, §7d): what each tool may do with a folder it did not write — a cloned
repository, an unpacked package, a download — and how the tests prove it.

## The rule

**Opening a folder never runs its code.** With the Froglet language server in VS Code, JetBrains or Neovim, opening a
folder and its files — reading, completing, hovering, navigating, seeing diagnostics — never runs Froglet code from it,
never starts a process, never loads a managed assembly or a native library from it, and never reaches the network.

**Running is always something you do.** `frog run`, `frog test`, `frog debug`, the editors' Run and Debug commands and
the MCP server's `frog_test` run the project's code, as running any program does. Even then, native code (`extern`
functions) runs only where you allowed it, never because the folder asked.

**Language-extension packages are data, and bounded.** A `froglet-package.json` can add syntax to the language, never
code: reading, activating and lowering it costs time and memory proportional to its size and to the source, and it can
never redefine the language's own keywords (see [Extension packages](#extension-packages)).

## What each tool may do with an untrusted folder

| Tool | Reads | Writes | Runs the folder's code | Starts processes | Loads assemblies or native libraries | Network |
|---|---|---|---|---|---|---|
| Language server (`froglet-lsp`) | `.flet`, `.fleti`, `project.pad`, `froglet-package.json`, `frog.lock`, `.frog/packages`, `.frogproj`, scenes | rendered contracts only (below) | no: it compiles, never executes | no | no | no |
| Language server of the frog written in Froglet (`frog lsp`) | `.flet`, `.fletx`, `project.pad`, `frog.lock`, `.frog/packages`; the pages, style sheets, shaders and files of C, Rust and other languages that a program names, with the headers they include, those of the machine's libraries among them | nothing | no | no | no | no |
| `frog check`, `frog doc`, `frog audit`, `frog list` | the same | of the project, only the certain repairs that `frog check` makes in its `.flet` files and prints (`--no-fix`, or `fix { auto = off }`, turns them off); frog's own cache in `~/.frog` | no | no | no | no |
| Compiler (`FletCompilation`, the project system) | the same | no | no | no | no | no |
| MCP server (`frog mcp`): `frog_check`, `frog_explain`, `frog_definition`, `frog_references`, `frog_hover` | the same | no | no | no | no | no |
| MCP `frog_fix` | the same | the fixes, only with `apply: true` | no | no | no | no |
| MCP `frog_test` | the same | no | yes, on the VM, under a budget | no | native libraries only with `--allow-native` | no |
| MCP `frog_verify_snippet` | the snippet it is given | a temporary copy of it | the snippet, on the VM, under a budget | no | never | no |
| VS Code extension | settings, the files above | no | only Run and Debug, in a trusted folder | the language server you installed; Run, Debug; pond's graph server, in a trusted folder | no | pond's page on `127.0.0.1` only |
| JetBrains plugin | the files above | no | only Run | the language server you installed; Run; pond's graph server, in a trusted project | no | pond's page on `127.0.0.1` only |
| Neovim plugin | the files above | no | no | the language server you installed | no | no |
| Browser playground | the code in the page | no | yes, in WebAssembly, in the page | no | no | no |
| `frog install`, `frog add`, `frog update` | manifests, `frog.lock`, the registry | `.frog/packages`, `frog.lock` | never: packages have no install scripts | no | no | the registry you configured |
| The same for [packages of other languages](foreign-packages.md), `frog remove` and `frog search` | the same, and the `Cargo.toml` files of the project | `project.pad`, `frog.lock`, `.venv`, the caches of cargo, pip, NuGet and `~/.frog` | no: the tools start outside the folder, and never the Python of a `.venv` that it brings; a Python package without a wheel is built, which runs its author's code, only with `--allow-build <name>` | cargo, pip, dotnet or java, each with a fixed list of arguments | no | crates.io, PyPI, Maven Central, NuGet, or the mirror you configured |
| `frog run`, `frog test`, `frog debug` | the project | build caches, and in `~/.frog/held` the hashes of the packages it was built from | yes: you asked to run it | the compilers of what the project is written in: the C compiler, `rustc`, cargo without the network, `javac`, the .NET SDK's; never a program that your `PATH` finds in the current folder | the `native` libraries the project declares | only what the program does |

### The language server

The server analyses a file by compiling it with the same compiler `frog` uses, to bytecode, and stops there: nothing it
compiles is ever executed. Its compilation host is the standard library plus the native *contracts* the project's
`.fleti` files describe — read as text, registered as declarations without implementations. It does not allow native
libraries, so an `extern` function is reported (`FLET1850`) and its library is never looked for or loaded. The only
lowering handlers it knows are the two built into Froglet (`froglet.lowering.lazyInstance`,
`froglet.lowering.generateEquality`); a package can name a handler, never bring one.

It writes one kind of file: when you go to the definition of a native the project's contracts do not declare, it renders
the host's contract into `obj/Froglet/language-server/<module>.fleti` (or the temporary folder for a loose script). The
module name must be a plain name (ASCII letters, digits, `_`, `.`, no `..`), and the server never writes through a
symbolic link on the way: a cloned repository whose `obj` points elsewhere gets the temporary folder instead.

The server moves its own working directory to the folder it is installed in as soon as it starts, so a folder it
analyses is never its current directory (on Windows, a process's current directory is one of the places native
libraries are searched).

`frog lsp` holds to the same rule and writes nothing at all. A header or a Rust file that a program names is read as text, by
readers written in Froglet (`Tools/FletSelfHost/Foreign`): no compiler, no `pkg-config`, no `cargo` is started, no build script
runs, and no library is loaded. What only a build could tell is not shown. The compilers of those languages run when you ask for
`frog build`, `frog run` or `frog test`.

### What `project.pad` can point to

| Line | What it does | What it can never do |
|---|---|---|
| `include <module>` | auto-includes a module the host registered | load a module the host did not register |
| `package <path>` | reads a `froglet-package.json` inside the project | read outside it: no `..`, no absolute path, no symbolic link in any component (`FLET1706`); more than 256 KB is never read (`FLET1740`) |
| `feature <name> [permissions]` | authorizes an installed extension feature | grant itself code: `compiler` only lets the feature use handlers the host registered |
| `native <library>` / `native <library> <platform> <path>` | authorizes a library name for `extern`, and names a shipped file | load it: loading happens at run time, in a host that allows native libraries |
| `dependency`, `registry`, package metadata | describe library packages for `frog`, and those of other languages, `"rust:regex"` | install anything: only `frog install`, `add` and `update` do; a build whose package is missing says so (`FLET1733`) and downloads nothing |
| `startup <file.flet> …` | names the entry for `frog run` | run when the folder is opened |
| any other first word | `FLET1501`, unless a host registered a directive provider for it | load the provider: directive providers, module providers, analyzers and lowering handlers are C# the host registers itself |

There is no manifest line that names an assembly, an analyzer, a generator or a host module. `Froglet.Generators` is a
Roslyn source generator for C# hosts: it runs inside `dotnet build` of the host's own C# code and is never reached from a
Froglet project. A Studio project (`.frogproj`) is read for its assets and scenes; the server ignores everything else in
it.

### The MCP server

`frog mcp` serves the language server's engine to an AI agent. Only two tools run code, and only on the VM:

- `frog_test` runs every `*_test.flet` (at most 5 000 files) with the standard library, whose only effect is printing into
  a captured buffer (16 KB per test). Each test has a budget of 1 000 000 000 instructions by default; a client may ask
  for at most 10 000 000 000. **Native libraries are refused**: a test that declares an `extern` does not compile
  (`FLET1850`). Starting the server with `frog mcp --allow-native` lets tests call native libraries, mapping those the
  installed packages ship; the tool then says so in its description and stops claiming to be read-only
  (`readOnlyHint: false`, `openWorldHint: true`).
- `frog_verify_snippet` compiles the snippet as a loose file in a temporary folder and runs it with the standard library,
  never native code, under a budget of 10 000 000 instructions by default (at most 1 000 000 000), output capped at
  64 KB.

`--allow-native` is a choice of whoever starts the server. A project's `.mcp.json` can ask for it — it is the command
line the client runs — and a client such as Claude Code asks you to approve a project's MCP servers before starting them:
read that command line before approving. `frog ai skills` never writes `--allow-native`.

### VS Code

The extension follows VS Code's [workspace trust](https://code.visualstudio.com/docs/editor/workspace-trust):

- `package.json` declares `capabilities.untrustedWorkspaces` as `limited` and lists `froglet.lsp.path` and
  `froglet.debug.adapterPath` under `restrictedConfigurations`: in Restricted Mode, VS Code itself ignores the folder's
  values of the two settings that name a program.
- The extension also resolves programs itself with the folder's trust in hand
  (`src/froglet-lsp-resolve.js`, `src/froglet-debug-resolve.js`). Two candidates are **chosen by the folder**: a workspace
  value of one of those settings (from its `.vscode/settings.json`), and a server or CLI built inside it
  (`Tools/FrogletLanguageServer/bin/…/FrogletLanguageServer.dll` or `Tools/FrogCli/bin/…/frog.dll` beside a
  `Froglet.sln`). In Restricted Mode both are skipped and the output channel says so; in a trusted folder each starts
  only after you said yes once to that exact program for that folder — a modal dialog, the answer kept in VS Code's
  global state, never in the folder. Declining uses the installed one.
- In Restricted Mode, Run and Debug are refused with a pointer to *Manage Workspace Trust*. Trusting the folder restarts
  the language server.
- The language server is started from your home folder, never from the opened one. The login shell's `PATH` is read
  once, from the home folder. `PATH` entries that are empty or relative — the current folder — are never searched, and
  the server is started by its absolute path.
- pond (Pond: Open Graph to the Side) compiles the project, so it starts only in a trusted folder, whichever pond
  was found; a workspace value of `froglet.pond.path` and `frog x pond` (the version the project's lock pins) are
  folder-chosen and asked about once. It starts from your home folder, never through a shell (a `.cmd` or `.bat` is
  refused), and never with `--allow-native`: frog asks its question about native code in a terminal you see. The
  panel loads only pond's page under a strict Content-Security-Policy and acts on the page's messages only after
  `src/pond-protocol.js` checked them; an `open` must name a file inside the project and the workspace once links are
  resolved ([`pond-graph.md`](pond-graph.md)).

### JetBrains

The plugin starts the server you installed (the `froglet.lsp.path` property, `FROGLET_LSP`, or the `PATH`, absolute
entries only), with your home folder as its working directory. A server built inside the project is started only if you
add `-Dfroglet.lsp.allowRepositoryBuild=true` to the IDE's VM options; otherwise the IDE log says it was skipped.

pond's graph starts only in a trusted project, from your home folder, never through a shell and never with
`--allow-native`; the JCEF browser loads only the plugin's own shell page and pond's address, refuses pop-ups and
every other address, and the plugin acts on the page's messages only after `PondProtocol` checked them
([`pond-graph.md`](pond-graph.md)).

### Neovim

The plugin starts `vim.g.froglet_lsp_path`, `$FROGLET_LSP`, or `froglet-lsp` from the `PATH` (absolute entries only, by its
absolute path), with `cmd_cwd` set to your home folder. A server built inside the repository is started only when your
own configuration sets `vim.g.froglet_lsp_allow_repository_build = true`; otherwise a notification says it was skipped and
how to allow it. A project's `.nvim.lua` could set that variable only if you enabled `exrc` and trusted that file with
Neovim's own `:trust`.

## Extension packages

A `froglet-package.json` declares syntax, annotations and lowering templates as data. It is read by
`FletPackageJsonReader`, activated by `use`, parsed by the extension-aware parser and expanded by `FletExtensionLowerer`;
every step is bounded. The numbers live in `FletPackageLimits` and in
`Examples/Froglet/packages/froglet-package.schema.json`.

### Hard limits

| Limit | Value | Code |
|---|---|---|
| Document size (UTF-8 bytes); a file over it is never read past the limit | 256 KB | `FLET1740` |
| JSON nesting (objects and arrays) | 32 levels | `FLET1741` |
| `optional` / `repeat` / `choice` nesting in a pattern | 4 levels | `FLET1741` |
| Expression-template nesting (`call` arguments, `binary` operands) | 8 levels | `FLET1741` |
| Features per package | 32 | `FLET1742` |
| Syntaxes per package (all features) | 128 | `FLET1742` |
| Annotations per package (all features) | 128 | `FLET1742` |
| Pattern elements per syntax, nested ones included | 64 | `FLET1742` |
| `repeat` `maxCount` | 256 | `FLET1742` |
| Declarations one syntax lowers to | 16 | `FLET1742` |
| Fields per declaration; handlers per declaration | 64; 8 | `FLET1742` |
| Annotation parameters; `call` arguments; metadata entries | 32; 32; 32 | `FLET1742` |
| Dependencies; entries of `requiredModules`, `incompatibleFeatures`, `permissions`, `interfaces`, `targets`, `contexts` | 64; 64 | `FLET1742` |
| Ids and names; identifiers; templates; free text | 128; 64; 256; 8 192 characters | `FLET1742` |

### Strict names

| What | Alphabet | Code |
|---|---|---|
| Package id, dependency id, syntax id | `[a-z0-9._-]`, starting and ending with a letter or digit, no `..` | `FLET1743` |
| Feature name, `incompatibleFeatures` | dotted lower-case identifiers (`vendor.feature`), so `use` and `feature` lines can name it | `FLET1743` |
| `requiredModules` | dotted lower-case identifiers | `FLET1743` |
| Keyword, capture, annotation, parameter, `call` name, `interfaces` | ASCII identifiers `[A-Za-z_][A-Za-z0-9_]*` | `FLET1743` |
| Handler id | ASCII letters, digits, `.`, `_`, `-` (handler ids name host C#, such as `froglet.lowering.lazyInstance`) | `FLET1743` |
| Punctuation, `repeat` separator | one to three ASCII symbols | `FLET1743` |
| Metadata key | ASCII letters, digits, `.`, `_`, `-` | `FLET1743` |
| Name and type templates | identifier characters, `?`, `.`, `<`, `>`, `,`, spaces and `{capture}` | `FLET1743` |

ASCII only: no two ids can look alike (a Cyrillic `а` is not an `a`).

### Core keywords

A syntax may not start with a core Froglet keyword, and an annotation may not be named like one or like the built-in
`@allow` (`FLET1744`): a package adds words to the language, it never redefines or shadows its own. The core keywords are
every keyword of the lexer (`var const ref if else while for in is break continue defer using try catch finally throw fun
return on event emit import include use as exclude export abstract static override class struct interface enum extends
init private readonly this super true false null`) and the words the parser or the manifest read by their text (`async
await extern match record step strict type with native module package feature new let yield case default switch do`).
The reader refuses such a package; activation refuses it again for a package a host builds in C#. A core keyword may
follow the package's own (`singleton class Name { … }`).

### Conflicts

Two packages can claim the same keyword or annotation in separate modules. Activating both in one module reports
`FLET1745` with both package and feature names. The project deny list applies before this check. Activating two
features of one package with the same keyword in the same category reports `FLET1707`.

### The expansion budget

Lowering one module may spend 100 000 units plus 16 per character of its source: every node lowering visits inside an
expansion, every declaration it produces and every 64 characters of generated text cost one. A legitimate expansion is
proportional to the source and always fits; a lowering that copies what it captures several times — each nested use
multiplying the work — stops with `FLET1746` long before it costs a second. A generated name or type over 1 024
characters, or a generated string over 64 KB, is also `FLET1746`. Extension constructs nest at most 16 deep, in the source
and in lowering (`FLET1711`).

The parser is bounded too: a `repeat` iteration that consumes no token ends the repeat (nested repeats can no longer
multiply empty matches), and a construct nested deeper than 16 is skipped with `FLET1711` instead of recursing.

### A lowering written in Froglet

A package may lower a syntax with Froglet of its own (`"kind": "froglet"`, handler `froglet.lowering.froglet`,
`Froglet/Extensions/FletFrogletLowering.cs`): that is code of the package running inside the compiler, so it runs only
where the project names the package (`features { lily.app = [lowering-code] }`; a host that authorizes every registered
feature never grants it), on a virtual machine with no capability: the pure part of `std` and `std.math`, no file, network,
process, environment, clock, worker or native code (an `extern`, or another native, is refused before it runs), runtime
grants `None`, 200 million instructions (`FLET5001`), 512 MiB allocated (`FLET5002`) and 4 MiB of answer. Its answer is
text, parsed and checked as any source is; it sees no structure of the compiler. Failures are `FLET1751` at the
construct. The amendment to `FROGLET_PLUGIN_HANDOFFS/04-json-language-modding.md` gives the contract, and
`Tests/Froglet.Tests/FrogletLoweringTests.cs` tries each way out.

## The proof

| Test | What it proves |
|---|---|
| `Tests/Froglet.LanguageServer.Tests/HostileProjectTests.cs` | The real server, started *in* a hostile folder (`Harness/HostileProject.cs`: `extern` by name and by path, a planted loadable library, a package asking for every permission and naming an unregistered handler, a manifest naming an assembly on six lines, a Studio project naming it too, canary executables, a planted server build, `.vscode/settings.json` pointing at canaries), opens every file and answers hover, definition, references, completion, symbols, semantic tokens and signature help; then the operating system (`lsof` on macOS, `/proc/<pid>/maps` on Linux) shows no file of the folder mapped into the server, `ps` shows no child, and no canary wrote its marker. A first test proves the inspection sees a library, an assembly and a child this test process loads and starts, so it can never pass blind. |
| `Tests/Froglet.Mcp.Tests/HostileProjectTests.cs` | The MCP tools on the same folder: the reading tools load nothing from it; `frog_test` refuses its native libraries (`FLET1850`); with `AllowNativeLibraries` the same call loads the planted library (the positive control); the tool list tells the truth about it. |
| `Tests/Froglet.Tests/PackageLimitsTests.cs` | One test per limit and per rule (`FLET1740`–`FLET1746`, `FLET1706` paths including symbolic links), limits accepted exactly at their value, the budget against exponential expression and statement expansions, the parser against nested empty repeats and 50 000 nested constructs, and seeded random inputs: 3 000 mutated documents over the reader and 250 random packages and sources over lowering. Every test runs under a timeout. |
| `Tests/Froglet.Tests/FrogDiagnosticCatalogTests.cs` | `frog explain` has an entry for every new code, and each failing example really reports its code while each fixed one compiles and runs. |
| `Tools/FrogCliSelfHost/tests/Lsp.sh` | `frog lsp`, on a program that names C, Rust and Froglet files, starts no process and writes no file. |
| `Editors/VSCode/test/froglet-lsp-resolve.test.js`, `froglet-debug-resolve.test.js`, `froglet-workspace-trust.test.js` | Folder-chosen programs are skipped when untrusted and marked when trusted; `package.json` restricts every setting that names a program; only the two known places start processes, behind their checks. |
| `Editors/PondEmbed/protocol-v1/*.json`, `Editors/VSCode/test/pond-*.test.js`, `Editors/JetBrains/src/test/java/com/frogengine/froglet/pond/` | Both editors accept and refuse the page's messages for the same reasons (paths out of the project, drive letters, `..`, streams, oversized or malformed messages, unknown types); `open` never leaves the project or the workspace, links included; pond starts from home with the agreed arguments, a batch file is refused, and pond stops when its stdin closes. |
| `Editors/Neovim/test/trust.lua` | A planted build is not started without the user's opt-in; the current folder is never searched; the server starts from home. |

## Known limits

- **Memory is not bounded on the VM.** `frog_test` and `frog_verify_snippet` bound instructions, not allocation: a program
  can double a string until the process runs out of memory. A memory budget for the VM is a follow-up.
- **Deeply nested ordinary code overflows the parser's stack.** A file of 100 000 nested parentheses stops the compiler
  with a stack overflow, which ends the process: opening it would crash the language server (no code runs). Extension
  constructs are bounded (above); a nesting limit for the whole parser belongs with the parser fuzzing queued in Part H.
- **Package paths are checked, then opened.** The checks are not atomic against someone changing the folder at the same
  moment; the host must not let the project change while it compiles (`FROGLET_SPEC.md`).
- **Windows.** The OS inspection in the tests needs `lsof` or `/proc`; on Windows the hostile-folder tests rely on their
  canary files alone.
- **JetBrains.** The plugin's changes were compiled against stubs of the IntelliJ classes they use; they were not run in
  an IDE.
