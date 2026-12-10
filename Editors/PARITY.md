# Parity — what the plugins can do, what the server covers

**This document is the mandatory prerequisite to any code deletion.** The rule of this work:
first draw up the list of what each plugin can do today, check that the
server covers every point, and **only then** remove the home-grown indexing. A
feature lost along the way is a regression, not a simplification.

Surveyed on 2026-07-29 on `Editors/VSCode` (version 0.9.0), `Editors/JetBrains` (0.9.0) and the
`froglet-lsp` 0.1.0 server.

> **State: parity reached, deletion done.** The three points that were blocking — **cross-file**
> definition, references and renaming — are resolved on the server side by
> `Tools/FrogletLanguageServer/Workspace/WorkspaceIndex.cs`. Both plugins have been migrated
> and their home-grown indexing deleted. The details are below.
>
> Correction of 2026-12-03 (audit F05): in VS Code, the deletion had removed only the providers. The
> 33 functions of `froglet-modules.js` that served them (definition, references, renaming, import
> completion, class members and context) were still there, reached only by the tests; they are removed
> with their test cases. The rest of the file still serves the code actions (auto-import) and the
> project diagnostics.

---

## VS Code — inventory of what exists

The extension weighs ~500 KB of JavaScript: `froglet-modules.js` (153 KB), `extension.js` (80 KB),
`generated-language.js` (67 KB), `froglet-symbols.js` (29 KB), `froglet-type-diagnostics.js`
(31 KB), `froglet-interfaces.js` (23 KB), `froglet-collections.js` (24 KB)… All of this **describes
the Froglet language a second time**.

### Registered providers

| Provider | Server | State |
|---|---|---|
| Diagnostics (`createDiagnosticCollection` ×2, home-grown type checker) | `publishDiagnostics` | ✅ **covered** — and by the real compiler |
| Completion (×2) | `textDocument/completion` | ✅ **covered** |
| Hover | `textDocument/hover` | ✅ **covered** |
| Definition (×2) | `textDocument/definition` | ✅ **covered**, including cross-file |
| Signature help | `textDocument/signatureHelp` | ✅ **covered** |
| References | `textDocument/references` | ✅ **covered**, the whole project |
| Rename | `textDocument/rename` | ✅ **covered**, multi-file edit |
| Formatting | *(nothing)* | ❌ **not covered — deliberately** → **kept in the plugin** |
| Code actions | *(nothing)* | ❌ **not covered** → **kept in the plugin** |

### What the server adds that no plugin had

| Feature | Plugins |
|---|---|
| Document symbols (outline) | ❌ none |
| Semantic highlighting | ❌ none |
| Completion of **scene entities** | ❌ none |
| Completion of **components** and their properties | ❌ none |
| Completion of **asset paths** | ❌ none |
| **Missing asset** diagnostic (`FROG2001`) | ❌ none |

### What is not language and **must stay in the plugin**

These points are not the business of a language server and must **not** be deleted:

- the **`froglet.runFile`** command and all the `froglet.runner.*` settings (VM/IL mode,
  function, event, arguments, instruction budgets, window size…);
- the **TextMate grammars** (`froglet`, `froglet-interface`, `froglet-project`): they
  color the file **before** the server answers, and LSP has no equivalent at
  load time;
- the **snippets** and the **icons**.

---

## What unblocked the deletion, and how

The initial survey listed three blockers. Two were lifted; the third was left to the plugin
knowingly.

**1 and 2 — cross-file definition, references and renaming.** Resolved by
`Workspace/WorkspaceIndex.cs`: every `.flet` of the project is analyzed and queried, **open
buffers taking precedence over the disk**. Renaming a symbol used in a modified,
unsaved file still finds it — a rename that read the disk would leave that
occurrence behind and break the project. `obj/`, `bin/` and `node_modules/` are excluded:
"go to definition" has no business in a build output.

The open file is queried **first** and wins: a local that shadows an exported name is
the user's intention, and jumping into another file would be a confidently wrong
answer.

Seven tests (`CrossFileTests.cs`) lock the whole thing down, including the one for the unsaved buffer and
the one for the ignored build output.

**3 — formatting.** Still not covered by the server, **deliberately**: `FROGLET_SPEC.md`
defines no canonical style. The formatter of both plugins is therefore **kept**. It is a
product decision, it belongs to the repository owner, and nothing was removed on the owner's behalf.

---

## What was deleted

### VS Code

| | Before | After |
|---|---|---|
| `src/extension.js` | 1817 lines | **762 lines** |
| Modules | 14 | **11** |

Deleted: `froglet-type-diagnostics.js` (the home-grown type checker),
`froglet-language-service.js`, `froglet-collections.js`, plus 24 functions in `extension.js` that had
become dead and the 51 tests that covered them.

Providers removed: completion, hover, signature, definition, references, rename,
module diagnostics. **Kept**: the run command and the `froglet.runner.*` settings,
TextMate grammars, snippets, icons, formatting, code actions, and the whole
`froglet-project` language (`project.pad`): the server serves it now; the extension's own line-format reader only speaks while the server is down, and never on a project block.

### JetBrains

| | Before | After |
|---|---|---|
| Java classes | 85 | **67** |
| Tests | 22 | **14** |

Deleted: 18 classes (345 KB) — the 7 annotators, the completion contributor, the parameter
info, the documentation provider, the reference contributor, the usages
provider, and the analyzers that only they used. Twelve declarations removed from
`plugin.xml`.

**Kept**: file types and `parserDefinition` (the PSI depends on them), fallback highlighting,
commenter, brace matcher, formatter and code style, the whole `FrogletProject` language, the
`gotoDeclarationHandler` to the C# bindings (specific to the engine, not to the language), the intentions,
the generate actions and the run action.

---

## JetBrains — API decision and migration

### The decision: **the platform's native LSP API**, not LSP4IJ

The prompt asked to evaluate **LSP4IJ** first, because the JetBrains platform only
publishes its LSP API in the **paid** IDEs. The decisive fact is in
`Editors/JetBrains/build.gradle.kts`:

```kotlin
rider("2025.3")
```

The plugin targets **Rider**, a **commercial** IDE. The `com.intellij.platform.lsp` API is therefore
**available** there, and LSP4IJ — which exists precisely to work around its absence in the
Community editions — would only bring an extra third-party dependency.

**Decision**: use `com.intellij.platform.lsp` (`LspServerSupportProvider`).

**Condition that would reverse it**, to watch: if the plugin must one day target IntelliJ IDEA
Community, PyCharm Community or Android Studio, the native API is not there and **LSP4IJ becomes
the right choice again**. It is the only question to ask again, and it arises when `sinceBuild` or
the IDE target changes — not before.

### State: migrated

`FrogletLspServerSupportProvider` declares the server; `FrogletLspServerLocator` locates it with
**exactly the same rule** as the other two plugins. It is the third implementation
of one and the same policy: the three editors share no language, so the rule cannot
be shared in code — only the behavior can, and a divergence would mean the same
problem reported three times in three forms.

Proof: `./gradlew test` → **86 tests, 0 failures**; `./gradlew buildPlugin` produces
`froglet-jetbrains-0.9.0.zip`. The Rider 2025.3 SDK is indeed downloaded and the compilation passes.

**Not proven**: no capture in a running Rider. This environment has no display.

---

## Go to definition on natives (2026-11-21)

Ctrl/Cmd-click on a native — `print`, `List.add`, `HttpServer`, a host's `createSprite`, an event in `on
game.update` — opens its declaration in the `.fleti` contract that declares it, as C# opens metadata and Python opens
stubs (LILYFRAME_PLAN.md Part G). Everything is in the server, so the three editors get it from the same requests.

| Request | What it answers on a native |
|---|---|
| `textDocument/definition` (Ctrl/Cmd-click, F12, peek) | The declaration line in the contract: function, type, member, constructor (`native init`), event, or module (on an `include`/`import` path). |
| `textDocument/typeDefinition` (new) | The native type of a variable, parameter, call or member result: `var evens = range(0, 10)` → `native type List`. |
| `textDocument/references` | From a use, or from the declaration inside the contract: every use in the workspace, matched by what each name resolves to — `xs.add` on a List is not a use of `Set.add`. |
| `textDocument/rename` | Refused on a native and inside a contract, with a reason (renaming every `print` would leave each call undefined). |

A package written in Froglet and installed with `frog` (`.frog/packages/<name>/`) opens its real `.flet` source:
the use of an imported name, the name inside `import json.{field}`, and a module path segment (`json.format`)
all resolve through the compiler's own lookup rule, before any name search — a project file declaring the same name
does not win over the import.

### Decisions

- **Order of resolution.** The file's own declaration in scope; then an imported name's real source; then the
  native contract; then a declaration of that name elsewhere in the project. A member is native first when its
  receiver's type is stated by the syntax (an annotation, a literal, a constructor call, a native function's or
  member's declared return type). When nothing types the receiver and the project declares no member of that name,
  every native type declaring it is offered as a list (`fun fill(items) { items.add(1) }` offers List, Set,
  PersistentList, SortedSet). There is still no type checker for partial trees to ask.
- **Which file opens.** The contracts the analysis registers for that file, in precedence order: the project's
  generated `obj/Froglet/interfaces`, the interfaces installed packages ship (`<package>/*.fleti` or
  `<package>/interfaces/*.fleti`, now also registered for analysis), then the first-party ones bundled beside the
  server. A contract that names the module but not the declaration is skipped as stale.
- **A contract that only lives in the server** — a module a host registers in code — is rendered by the compiler's
  own generator (`FletLibraryInterfaceGenerator`) into a **read-only cached file**: `obj/Froglet/language-server/
  <module>.fleti` in a project, `<temp>/froglet-lsp/contracts/<hash>/<module>.fleti` for a loose script. A file,
  not a virtual document behind a custom URI scheme: every editor opens a `file://` location with no client code,
  while a content provider would have to be written three times. It is rewritten only when the host's contract
  changes, and starts with two comment lines saying where it came from.
- **A contract is a read-only document, not Froglet source.** The Froglet parser has no `native` declarations: an
  opened `std.fleti` used to get a Froglet syntax error on every declaration, and the workspace index read
  `native fun print` as a method named `print`. Contracts now get no Froglet diagnostics, an outline from the
  contract reader (module → types → members), no Froglet completion, hover, signature help or semantic tokens,
  and `.fleti` files are no longer indexed as Froglet source. Inside a contract, a type named in a signature opens
  that type's declaration. The editors also refuse edits to contracts the user does not own (below).

### Found and fixed on the way

- Interface discovery started one folder too high: a script at the root of a project never saw the project's own
  `obj/Froglet/interfaces` (a Studio layout with `Scripts/` hid it).
- A file whose discovery saw two copies of one module (FrogEngine's own root sees `Froglet/Interfaces` and
  `Editors/VSCode/interfaces`) got no analysis at all: the host refused to build ("Module 'http' is already
  registered"). Each module is now registered once, the project's generated contract first, and a host that still
  cannot build falls back to the standard one with a warning.
- A module read from a contract registered every member as a method, so the editor's analysis disagreed with
  `frog check` on correct code: `HttpServer()` was "Undefined function 'HttpServer'" (no constructor),
  `server.port` "Undefined native property", and `server.get("/", handler)` did not exist (the reader stopped at the
  `)` inside `fun(HttpRequest, HttpResponse): Void` and split its commas). `native init(…)` is now the type's
  constructor with its declared parameters, `native property x: T` a property of type `T` (writable when documented
  `Writable: yes.`), and parameter lists balance their parentheses. `ContractConstructorTests` compares the
  contract-backed host with the real http module: same registrations, same diagnostics on the same programs.
- A contract line holding only spaces threw while reading, and the project lost every native that contract declares.

### Per editor

| Editor | State |
|---|---|
| VS Code | **Verified end to end** in VS Code with the extension under development: a real Cmd-click (sent through the renderer) on `print` opens the bundled `std.fleti` at `native fun print`, on `numbers.add` at `List.add`; peek on `numbers.length` shows the List property; references from the contract's `print` list the call in `main.flet`; the opened contract shows 0 problems and an outline. `Editors/VSCode/test/e2e/run-navigation-e2e.sh`, captures in `Editors/VSCode/test/e2e/proof/`. No extension change was needed: `.fleti` files are already `froglet-interface` documents sent to the server. |
| Neovim | **Verified headless** (Neovim 0.11, `nvim --headless --clean -l Editors/Neovim/test/navigation.lua`): `gd` on `print` and on `numbers.add` lands on the declaration lines, the contract attaches with no diagnostics, references from it reach the project. One plugin fix: Neovim started a *second* server for a contract outside the project root, which knew nothing of the project; a `.fleti` buffer now joins the server of the buffer it was opened from (`server.root_for_buffer`, used by both `lsp/froglet_lsp.lua` and `setup()`). This also replaced the 0.11 config's `"*.frogproj"` root marker, which root markers take literally and never matched. `vim.lsp.buf.type_definition()` gives the new type definition. |
| JetBrains | **Not verified**: no Rider session in this environment. The platform LSP client sends the same `textDocument/definition`; `.fleti` files are already a supported file type of the LSP descriptor, and `FrogletInterfaceWritingAccessProvider` already makes them read-only. The plugin's own `gotoDeclarationHandler` only maps exported Froglet classes and variables to generated C# bindings, so it does not compete with native navigation. |
| Agents (`frog mcp`) | **Same answers, same code.** The order above lives in one protocol-free class, `Workspace/SymbolNavigation.cs`, which the language server's `NativeNavigator` turns into LSP locations and the MCP server's `frog_definition` / `frog_references` into lines and columns (`origin`, `native`, `rendered`, `ambiguous`, `matchedBy` in the answers). Positions inside a `.fleti` contract are accepted too. `frog mcp`'s analysis host registers `std` only (`frog check` also adds `http`), so `HttpServer` resolves there when a contract declares `http` — a project's generated one, a package's — and the MCP server ships no contracts beside itself, so `std` opens a rendered copy. Covered by `Tests/Froglet.Mcp.Tests/NativeNavigationToolTests.cs`. |

### Contracts the user does not own open read-only

A contract describes natives a host implements: editing a copy the user does not own changes nothing the host
provides, and saved, it makes the editor and the program disagree. So, as C# metadata and Python stubs do, those
contracts open read-only.

**Which ones** (`Tools/FrogletLanguageServer/Engine/ContractAccess.cs`, the only place the rule is written):

| Owner | Where | Read-only |
|---|---|---|
| `bundled` | the first-party contracts beside the server (`<server>/interfaces/`) | yes |
| `generated` | anything under a project's `obj/Froglet/` (the build's `obj/Froglet/interfaces`) | yes |
| `rendered` | `obj/Froglet/language-server/` and `<temp>/froglet-lsp/contracts/` (the server's own copies) | yes |
| `package` | `.frog/packages/<name>/…` (installed with frog) | yes |
| `user` | any other `.fleti` — a source file of the workspace, such as a library author's own contract, or this repository's `Bundled/std.core/interfaces/std.fleti` | **no** |

**Editors ask, they do not guess.** The server answers `froglet/contractAccess` (`{ uris }` → one
`{ uri, readOnly, owner, reason }` per URI), announced as `experimental.frogletContractAccess` in the `initialize`
result so a client never asks a server that cannot answer. No editor restates the rule from paths.

**The server cannot be fooled by an edited buffer.** It never reads a contract from an editor buffer: analysis
registers contracts from disk, navigation reads them from disk, the workspace index does not index `.fleti`, and a
rendered copy that differs from the host's rendering is rewritten. `ContractAccessTests` opens the bundled
`http.fleti` with a buffer that deletes `HttpServer` and `listen` and shifts every line: analysis still knows both,
and go-to-definition still lands on the line the file on disk has.

| Editor | How | State |
|---|---|---|
| VS Code | **A read-only content provider**, scheme `froglet-contract:`. Every location the server returns to a read-only contract — Cmd/Ctrl-click, F12, peek, type definition, references — is rewritten to that scheme by the client's middleware, and the provider serves the file from disk; the URI converters map it back to `file:` on the wire, so the server still answers outline, definition and references inside it. Chosen over `workbench.action.files.setActiveEditorReadonlyInSession` alone because that command only acts on the **active** editor, and a peek view never is one: peeked contracts would have stayed editable. The command is still used for the other way in — a contract opened as a plain file from the Explorer or Quick Open is made read-only in the session when it becomes active. A status-bar lock, "Read-only contract", carries the server's reason as its tooltip. (`src/froglet-contracts.js`) | **Verified end to end**: typing into the std contract after a real Cmd-click leaves it unchanged and clean, and VS Code answers "Cannot edit in read-only editor"; the same file opened from disk is refused too; the project's own `interfaces/garden.fleti` accepts the edit. Captures `test/e2e/proof/readonly-*.png`. |
| Neovim | On attach, the plugin asks the server and sets `readonly` and `nomodifiable` on a read-only contract, keeping the reason in `b:froglet_contract_reason` (`server.protect_contract`, called from both `lsp/froglet_lsp.lua` and `setup()`). An edit then fails with Neovim's own E21. | **Verified headless** (`test/navigation.lua`): the std contract is `readonly` + `nomodifiable` and refuses `nvim_buf_set_lines`; the project's own contract stays modifiable and accepts an edit. |
| JetBrains | Unchanged: `FrogletInterfaceWritingAccessProvider` already makes **every** `.fleti` non-writable, so every contract the user does not own is read-only there. | **Gap, not closed here**: the user's own `.fleti` is read-only too. Closing it means asking `froglet/contractAccess` — asynchronously, since the platform asks the provider synchronously, then caching per file — and that cannot be compiled here: the Gradle build needs the Rider 2025.3 SDK, which is not cached on this machine (about 2 GB). Untested Java was not shipped. |

## Debugging (Debug Adapter Protocol)

The debugger is one server, `froglet debug` (`Froglet.DebugAdapter`, started by `Tools/FrogletCli`), speaking the
Debug Adapter Protocol on stdin/stdout and driving the program on the bytecode VM. Each editor only needs a
DAP client pointed at it.

The same server is the run layer the editors share for the other backends (2026-12-10): a launch request with
`"backend": "il" | "native" | "web"` (`"profile": "release" | "dev"` for native) makes it start `frog run --il`,
`frog run --native [--dev]` or `frog build --target web` as a child process (`Froglet.DebugAdapter/BackendRun.cs`),
stream its output, report a native build as DAP `progressStart`/`progressEnd`, and kill it on terminate. None of those
tiers has debugger hooks, so breakpoints stay unverified there and the console says so. The run commands of the three
editors map onto the same `frog` command lines:

| Editor | Run command | Run/Debug configurations |
|---|---|---|
| VS Code | Run Froglet File: VM, IL, Native (release), Native (dev build), Web | one per backend in the Run and Debug view, and snippets |
| Neovim | `:FrogletRun [vm\|il\|native\|native-dev\|web]` in a terminal split | `froglet` adapter and one configuration per backend, registered with nvim-dap when it is installed |
| JetBrains | Run Froglet File: the same five modes; native shows a cancellable status-bar task | LSP4IJ's generic DAP configuration with `"backend"` (below) |

| Editor | State |
|---|---|
| VS Code | `contributes.debuggers` (type `froglet`), `contributes.breakpoints`, launch snippets, F5 on a `.flet` without `launch.json`, dotted-name hovers (`src/froglet-debug.js`). Verified end to end in VS Code 1.147 by `Editors/VSCode/test/e2e/run-debug-e2e.sh`. |
| Neovim | `lua/froglet/run.lua` registers the `froglet` adapter (`frog debug`) and a configuration per backend with nvim-dap; `test/run.lua` checks the registration headless. Not verified in a dap session here. |
| JetBrains | **No run configuration ships.** See below. |

### JetBrains: why there is no debug run configuration

The brief was to add one *if the plugin's LSP4IJ supports DAP*. The plugin does not use LSP4IJ: it uses the
platform's own LSP API, `com.intellij.platform.lsp` (decision recorded above). That API covers the Language Server
Protocol only; it has no Debug Adapter Protocol client, so there is nothing for a run configuration to hand
`froglet debug` to. Writing a DAP client inside the plugin (XDebugger process, breakpoint types, a session bridge)
would be a project of its own.

LSP4IJ, by contrast, has its own DAP client, with a generic "Debug Adapter Protocol" run configuration. That
changes the picture under the same condition the LSP decision already names: if the plugin moves to LSP4IJ, a
Froglet debug run configuration becomes a small descriptor around `froglet debug`. Until then, a user who installs
LSP4IJ next to this plugin can configure its generic DAP run configuration with the command `froglet debug` (or
`dotnet <path>/FrogletCli.dll debug`) and a launch request `{"type": "froglet", "request": "launch", "program":
"<file.flet>"}`; adding `"backend": "native"` runs it natively through the same adapter. Neither path was verified in this environment, which has no JetBrains IDE session to drive.

## Folders you did not write (2026-11-21)

Opening a folder never runs a program that folder chose: every editor starts only the language server the user
installed, and a program the folder chose — a workspace value of an executable setting, or a build inside the folder —
needs the user's consent given outside the folder. The server itself only reads (`Docs/froglet/security.md`, proved by
`Tests/Froglet.LanguageServer.Tests/HostileProjectTests.cs`).

| Editor | Folder-chosen executable setting | Build inside the folder | Server's working directory | Run / Debug in an untrusted folder |
|---|---|---|---|---|
| VS Code | `froglet.lsp.path`, `froglet.debug.adapterPath` are `restrictedConfigurations` (ignored in Restricted Mode); in a trusted folder, a one-time dialog per folder and program | skipped in Restricted Mode; one-time dialog when trusted | home folder | refused |
| Neovim | none (settings are the user's Lua) | only with `vim.g.froglet_lsp_allow_repository_build = true` | home folder (`cmd_cwd`) | no run command |
| JetBrains | none (a system property) | only with `-Dfroglet.lsp.allowRepositoryBuild=true` | home folder | Run is the IDE's own action |

All three search the PATH in absolute entries only and start the server by its absolute path. Verified: VS Code by
`npm test` (`test/froglet-lsp-resolve.test.js`, `froglet-debug-resolve.test.js`, `froglet-workspace-trust.test.js`),
Neovim by `test/trust.lua`; JetBrains compiled against stubs only (no IDE session or Gradle here).
