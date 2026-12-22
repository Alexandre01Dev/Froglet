# Changelog

## 0.9.5

Released with frog 0.1.2 (the 0.1.1 release carried 0.9.0). Everything under "Unreleased" below ships in it.

## Unreleased

- The extension watches the files of other languages that a program can name (`physics.h`, `words.rs`, `page.html`, `sea.dew`…)
  and Froglet files changed outside the editor. With `frog lsp`, which also asks for the text of those that are open, an edit of
  a header shows at once in the programs that import it, saved or not; the header keeps its own language server.
- Run natively and build for the web. **Run Froglet File** offers Native (C, release), Native (C, dev build) and
  Web, through `frog run --native [--dev]` and `frog build --target web`, also where the engine's Core runs VM and IL.
  Launch configurations take `"backend": "vm" | "il" | "native" | "web"` (and `"profile"`, `"entry"`, `"args"`):
  `frog debug` runs the non-VM backends through `frog` without the debugger, with the native build as a progress
  notification. The Run and Debug view lists the active file on every backend. The same adapter serves JetBrains
  (LSP4IJ) and Neovim (nvim-dap).

## Unreleased (before 0.9.5)

- New command **Pond: Open Graph to the Side**, with a button in a Froglet file's title bar: Tadpole, pond's graph,
  in a panel beside the editor that follows the active editor and the cursor: by default the function under the
  cursor (its callers and callees, or its statements when the cursor is in its body; the panel's title names it),
  with the file's wires, the module and the project map in the panel's picker; a click opens a box's file at its
  line, and the panel takes the editor's theme. A pond with no editor page, or a page that stays silent, is said in
  the panel (with the pond version and a Retry button), not left blank.
  pond's page must allow every ancestor of the panel's frame (rame-ancestors ... vscode-file://vscode-app): without it
  VS Code's own window blocked the page, which showed as a blank panel. One `pond view --serve` per project, started from the home folder and stopped with VS Code; never in an
  untrusted folder, never with `--allow-native`. New setting `froglet.pond.path`. The protocol with the page and its
  shared cases are `Editors/PondEmbed/protocol-v1`.
- The manifest is `project.pad` (Docs/MANIFEST.md): the language `froglet-project` covers `project.pad`, any `*.pad`
  file and the legacy `froglet.fletproj`, with the frog icon of `.flet` files; its grammar colours the project block.
  A valid project block no longer shows `FLET1501` on every line: the extension's own line-format reader now speaks
  only while the language server is down, and never on a block. The server offers the quick fix « Rename to
  project.pad and convert to the project block » on an old manifest.
- The `.vsix` carries the language server (`server/`, a portable build run with `dotnet`; `npm run package` publishes
  it), used when nothing else is found: the extension works in any folder with only the .NET 10 runtime installed,
  instead of failing with `spawn froglet-lsp ENOENT`. `FrogletLanguageServer`, the name `dotnet publish` gives the
  launcher, is found on the PATH as well as `froglet-lsp`, and `froglet.lsp.path` may name the folder holding the
  server. `dotnet` is found by its absolute path (PATH, `DOTNET_ROOT`, the installers' folders).
- Before starting the server, the extension checks its file, `dotnet` and the .NET runtime it asks for; what is
  missing is said in words with buttons (choose the server, open the settings, get .NET, build it in a checkout).
  New command: **Froglet: Restart Language Server**.

- Run works outside the engine: where no `Core/Core.csproj` is above the file (the froglet repository, a project of
  one's own), the Froglet CLI runs it through `frog run` — `froglet.cli.path`, the checkout's build of
  `Tools/FrogCli` (else `dotnet run --project Tools/FrogCli`), or `frog` on the PATH, with the workspace trust rules
  of the language server. With none found, the message says how to build it.
- When the language server cannot start in a froglet checkout with no build of it, the message gives the build
  command (`dotnet build Tools/FrogletLanguageServer -c Release`).
- Add a Froglet debugger (`debuggers` contribution, type `froglet`): launch a `.flet` file or a project, F5 without
  a `launch.json`, breakpoints with conditions, hit counts and log points, stepping, pause, typed variables, watch
  and hover expressions on dotted names, and stops on uncaught runtime errors. The adapter is `froglet debug`, found
  through `froglet.debug.adapterPath`, `FROGLET_DAP`, the PATH or a repository build.

## 0.9.0

- Add interfaces, abstract classes/methods, single base-class inheritance, interface inheritance/implementation,
  dynamic-dispatch-aware type analysis, inherited member completion, and FLET1415-FLET1428 diagnostics.
- Add `readonly` and `private` class fields, enforce immutable `const` semantics, filter private member completion,
  and describe getter-only/omitted C# wrapper exposure.
- Add a standalone Froglet run action with VM/IL selection, optional named function and repeatable scalar arguments,
  shared whole-file IL modules with Core event dispatch, instruction/window settings, Core discovery, and unmodified
  runner output.
- Coordinate the shared `FletIlCompiledModule` initializer/event-handler backend, preserving script state across
  callbacks and reporting unsupported mixed VM/IL cases explicitly.
- Align backend status with the complete 51-opcode IL emitter and keep unannotated `Any` parameters gradual without
  speculative operator warnings; constructor calls continue to infer their declaring class.
- Support `--function` and scalar `--arg` values in VM as well as IL, label VM function tasks explicitly, accept
  `null`, and reject structured CLI values.
- Add optional IL `safe`/`exact` instruction-budget UI and command validation while preserving no-budget as the
  recommended performance default and VM accounting as exact.
- Add `ref` parameters and call modifiers, local reference aliases, invariant type diagnostics, and writable native
  property metadata for `Sprite.x` and `Sprite.y`.
- Highlight and parse compound assignment tokens for mutable variables/ref aliases, Froglet fields, writable native
  properties, and List/Map indexes; support indexes as `ref` targets and writable native property assignment.
- Validate exact class value-method signatures and the required `equals`/`hashCode` pair used by display, equality,
  List search, and Map hashing.
- Add matching Froglet construct and class-hook snippets, including collection/range `for` forms and game events.
- Add JetBrains Generate-action parity through the shared language contract and preserve `.fleti` writable-property
  documentation in editor fallback metadata.

## 0.8.0

- Accept and index entry-module exported classes and typed globals used by `Froglet.Sdk` C# bindings.
- Show generated `PlayerFlet` / `GetPlayer` names in completion and navigate to a physical
  `FrogletBindings.g.cs` declaration when compiler-generated files are emitted to disk.
- Add `FLET4005`–`FLET4007` metadata and explicitly avoid real-time certification claims for generated methods.
- Align statically known operator diagnostics with compiler `FLET1224`, including unary minus.
- Report `FLET1206` when a `const` binding is assigned and flag unsupported compound assignments such as `+=`.
- Resolve imports from the nearest parent containing `main.flet` when `froglet.entryFile` is not configured.
- Parse recursive type references while accepting only `List<T>`, infer literal element types, and propagate `T`
  through indexing, `removeAt`, `add`, and collection-loop bindings.
- Support negative List indexes and allocating slices, including optional bounds, static diagnostics, and
  real-time restrictions.
- Resolve standalone entry files from the nearest `froglet.fletproj` as well as `main.flet`, so manifest
  auto-includes such as `core` participate in completion and undefined-call diagnostics.
- Keep diagnostics for every Froglet project visible when another file is opened, and discard stale asynchronous
  refreshes instead of clearing the entire workspace collection.

## 0.7.3

- Align known invalid operator diagnostics with compiler validation (`FLET1224`) while preserving runtime warnings
  for gradual `Any` operands.

## 0.7.2

- Preserve native member property types through inferred variables such as `var x = player.x`.
- Treat class method declarations/member calls and recursive function calls as typed callables instead of undefined
  global functions or `Any` values.
- Resolve typed `this.field` operands during arithmetic diagnostics.

## 0.7.1

- Diagnose undefined calls and offer exact import quick fixes for known native and exported source functions.
- Report known invalid arithmetic operands and warn when an `Any` operand defers the check to runtime.
- Keep default/project auto-includes and per-file exclusions authoritative for these diagnostics.

## 0.7.0

- Discover unimported Core and exported source functions in completion, show their defining module, and insert the
  exact missing import when selected.
- Register and validate `froglet.fletproj`, discover the nearest parent manifest, complete/navigate included native
  modules, and apply its auto-includes to every Froglet source module.
- Parse, highlight, format, and complete module-scoped `exclude`, while preserving explicit-import priority and local
  shadowing and reporting automatic-name conflicts.
- Keep automatic functions and native types globally available without generating unsupported imports such as
  `import core.Sprite`.

## 0.6.1

- Keep callable completions such as `print` visible for executable entry-file statements while preserving type-first declaration completion.
- Add Froglet file icons for `.flet` and `.fleti` files using the FrogEngine frog asset.

## 0.6.0

- Register `.fleti` separately and add physical native function/type/member parsing, documentation, and preferred
  Go to Definition with packaged descriptor fallback.
- Add List/Map literal inference, exact member completion, hover, active-parameter signature help, bracket formatting,
  and conservative collection diagnostics.
- Add scoped allocation-free `for`/`in` collection iteration and integer range loops with contextual `step`.
- Add loop-aware `break`/`continue` completion and conservative FLET1222/FLET1223 diagnostics.
- Add document formatting for `.flet` and `.fleti` blocks and multiline collection literals.

## 0.4.0

- Add grouped and wildcard source/native import completion, expansion, navigation, rename, and conflict diagnostics.
- Add entry-module classes, `this`, constructor/type/member completion, navigation, rename, and structural diagnostics.
- Add every implemented type-first variable and class-field layout while preserving declaration form.
- Drive native completion, hover, return inference, and active-parameter signature help from generated descriptors.
- Add typed and dynamic `init` constructor indexing, completion, hover, signature help, inference, and conservative
  constructor/constant-field diagnostics.

## 0.3.0

- Add `import` and `export` syntax for Froglet source modules.
- Add native/source import completion and cross-file source-symbol navigation.
- Add module visibility rules and FLET1301-FLET1309 diagnostic metadata.
- Add cross-file references, collision-checked rename, structural module diagnostics, and `froglet.entryFile`.

## 0.2.0

- Add optional type annotations, canonical type highlighting, and `null` support.
- Add type-aware String and Sprite member completion with real-time and allocation notes.
- Add Core compatibility globals, diagnostic metadata, and conservative annotation quick fixes.

## 0.1.0

- Add `.flet` file registration, TextMate highlighting, comments, brackets, indentation, snippets, and completion.
- Generate syntax rules and standard symbols from shared Froglet editor metadata.
