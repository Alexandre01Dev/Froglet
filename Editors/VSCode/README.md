# Froglet Language for Visual Studio Code

For a platform-specific package, set `FROG_NATIVE_SERVER` to an absolute path
to the native `frog` built from this checkout, then run `npm run package -- --target darwin-arm64`
for Apple Silicon. Start with an empty `server/` folder. This package runs
`frog lsp --stdio` without .NET and includes the grammar sources for Go to
Definition. Explicit server settings still take precedence.

This extension provides incremental editor support for FrogEngine's `.flet` scripts and read-only `.fleti` native
declarations. Its grammar, language
configuration, snippets, keywords, native functions, and event names are generated from the shared metadata under
`Editors/Language`.

## MOSS (`.moss`)

The default `MOSS` language is intended for **typed** MOSS, with a hand-maintained TextMate grammar, block comment
commands, bracket pairs and indentation. It highlights declaration-shaped `tokens`, `breakpoints` and
`style name extends parent` blocks, nested conditions, units, dotted references and `//`/`/* ... */` comments. The
opening brace must be on the declaration line. A CSS grammar is included as a fallback outside recognized typed blocks;
this is not pure CSS mode and the heuristics can misclassify valid CSS selectors and `//` in CSS values or URLs.

For **standard CSS**, select VS Code's built-in `CSS` language instead: open the file, click `MOSS` in the status bar
(or run **Change Language Mode** from the Command Palette), and choose `CSS`. This uses the CSS grammar without the
MOSS grammar or Froglet providers. To default every `.moss` file in a workspace to CSS, add to its settings:

```json
{ "files.associations": { "*.moss": "css" } }
```

Remove that association, set it to `"moss"`, or choose `MOSS` for an individual file to return to typed highlighting.
CSS language services and diagnostics belong to VS Code, not a MOSS validator; they may not understand future CSS.
LilyFrame's typed and CSS web modes are selected explicitly by the build/host, independently of this editor setting.
Neither highlighting nor the extension parses or validates MOSS: there is no MOSS semantic LSP, completion, editor
formatter, or `.moss`-to-Froglet module provider.

The Node suite includes structural grammar checks. When a compatible VS Code installation supplies its bundled
TextMate/Oniguruma engines, it also tests real scopes for CSS, typed MOSS and Froglet; otherwise that test is skipped.
Set `VSCODE_APP_ROOT` to VS Code's `resources/app` and `VSCODE_ELECTRON` to its Electron executable for a non-default
installation. These scope checks are not an interactive Extension Development Host test.

Features for Froglet include:

- syntax highlighting for implemented keywords, `null`, literals, annotations, and canonical/native type names;
- comment toggling, automatic closing pairs, brace matching, and formatting for blocks and collection literals;
- generated snippets for functions, conditionals, both `for` forms, classes, constructors, game events, and class
  `toString`/`equals`/`hashCode` hooks;
- context-aware completion for implemented keywords, canonical types, `game.*` events, standard-library/Core globals,
  top-level functions, typed parameters, globals, and lexically visible local variables;
- name-first declarations plus all implemented type-first layouts (`Sprite player`, `var Sprite player`, and
  `const Sprite player`) without rewriting the source layout;
- exact `String`, `List`, `Map`, and `Sprite` member completion with signatures and real-time/allocation status;
- generated native descriptors drive completion details, return-type inference, hover summaries, parameter
  documentation, and signature help with active-parameter tracking;
- source/native import-path completion, exposing only explicitly exported source functions;
- automatic import edits for exported source functions and types, with the defining module shown in completion,
  and import quick fixes for undefined source symbols; native function quick fixes are supplied by the extension;
- unused named imports are warned and dimmed by the language server, including individual names in grouped imports;
  detection is conservative by identifier name, ignores comments and string text, and does not flag wildcard imports;
- nullable named collections offer quick fixes to skip a loop with `collection?`, require it with `?? throw Error(...)`,
  or guard a statement with `if (collection != null)`; unused imports offer removal of the unused name only;
- opt-in [Flint project profiles](../../Packages/flint/README.md) share strict validation with the compiler;
  disallowed null-handling fixes are omitted and type-first declarations can be rewritten with explicit mutability;
- exact `project.pad` registration and highlighting, nearest-parent discovery, validation, registered-module
  completion, and Go to Definition from `include <module>` to its physical or packaged `.fleti`;
- module-scoped `exclude <module>` highlighting, completion, formatting preservation, and filtering of automatic
  functions, while explicit imports retain priority and local declarations shadow automatic names;
- grouped (`module.{one, two}`) and wildcard (`module.*`) import expansion and conflict diagnostics;
- imported function completion with signatures, cross-file definitions, references, and collision-checked rename;
- conservative module diagnostics for invalid/private imports, cycles, conflicts, invalid exports, and executable
  declarations in imported files;
- undefined-call diagnostics with quick fixes for importable native/source functions, known incompatible arithmetic
  errors, constant-assignment errors, unsupported compound-assignment errors, and warnings when arithmetic remains
  dynamic because an operand is `Any`;
- conservative quick fixes for adding unambiguous literal or `createSprite(...)` type annotations;
- entry-module class parsing, typed `init` constructors, constructor/type completion, `this`, typed mutable,
  `const`, `readonly`, and `private` fields, access-aware member completion and diagnostics, definitions, references,
  and rename;
- interface and abstract-class parsing, single base-class inheritance, multiple implemented/inherited interfaces,
  hierarchy-aware completion/assignability, abstract contract diagnostics, and inherited member navigation;
- entry `export class` and typed exported-global indexing for `Froglet.Sdk`, with generated `*Flet`/`Get*` names in
  completion and navigation to a physical `FrogletBindings.g.cs` when generated files are emitted to disk;
- suppression of completion inside comments and strings;
- `throw`, `try/catch`, the built-in `Error` type, and `runtime.error`; local catches handle explicit Froglet
  throws plus VM/native runtime failures, while `runtime.error` observes only uncaught errors;
- physical `.fleti` parsing and preferred navigation for native functions, types, properties, and methods, with
  generated descriptor fallback when declarations are unavailable;
- List/Map literal inference, native member hover/signature help, and conservative collection diagnostics;
- scoped allocation-free collection iteration and integer range loops with contextual `step`.
- `ref` parameters, explicit call-site modifiers, local aliases, writable native-property and List/Map index targets,
  invariant type checks, and all compound assignments (`+=`, `-=`, `*=`, `/=`, `%=`) on mutable bindings, fields,
  native properties, and indexes.
- a **Run Froglet File or Project...** editor action with a VM/IL selector, manifest startup target overrides,
  an optional named function/event, repeatable scalar
  arguments, VM instruction/window settings, and unchanged runner output in a dedicated task terminal.

## Run a Froglet file or project

Open a physical `.flet` or `project.pad` file and select the run icon, **Froglet: Run Froglet File or Project...**
from the Command Palette, or the editor context-menu action. Where a `Core/Core.csproj` is above the file or the
workspace folder (a FrogEngine-Csharp checkout), the engine's Core runner runs it, Core window projects included; see
[Run without the engine](#run-without-the-engine) for everywhere else. Select VM for bytecode/Core scenes. For a project
manifest, choose one mutually exclusive startup override: a relative root `.flet` path, a function identifier, or a
qualified event name. The manifest's `startup` declaration is used when no override is selected. Function and event
targets accept a JSON scalar array such as `[42, true, "hello world", null]`; every value becomes one `--arg` option. VM
function mode initializes the module, preserves globals, and applies an independent instruction budget to initialization
and invocation. Objects, Lists, Maps, and `ref` arguments require `FletVirtualMachine.InvokeFunction()` from C#.
Function mode rejects Core window projects in both backends. The `froglet.runner.root`, `froglet.runner.function`, and
`froglet.runner.event` settings are mutually exclusive and map directly to the CLI overrides.

With no function, IL executes the whole file through one shared typed .NET IL module containing the initializer and
event handlers. Supported Core window scripts use IL dispatch for `game.start`, `game.update`, and
`game.fixedUpdate`, preserving globals, collections, and objects across callbacks; unsupported mixed VM/IL cases are
reported explicitly rather than silently rewritten.

Advanced defaults are available under `froglet.runner.*` for the initial mode, root/function/event targets and arguments, instruction
limit, IL budget mode, window width/height, and title. The old `ilFunction`/`ilArguments` settings remain as deprecated
compatibility aliases. The task invokes `dotnet` directly and does not rewrite the runner's backend, timing,
instruction count, result, or cache output. Strict function IL never falls back. All 51 Froglet bytecode opcodes are
IL-capable, including dynamic values, classes, collections, native members, and references. Remaining gaps are IL
hot reload, source-mapped IL errors, persistent caching, AOT emission, and stricter mixed VM/IL fallback policy.

IL budgeting defaults to **Off**, the recommended performance setting with no generated counter, wrapper, or checks.
**Safe** checks function entries and taken backward loop edges with a low-overhead approximate count. **Exact**
deterministically counts every reachable Froglet opcode in basic-block batches with more overhead. Both require a
positive maximum, reset for each root invocation, and report `FLET5001` when exceeded. The terminal preserves
`IL instruction budget` and `Budgeted IL instructions` output unchanged.

### Run without the engine

In the froglet repository, or a project of your own, no `Core/Core.csproj` is above the file: the Froglet CLI
(`frog run`) runs it instead. Run looks for the CLI in this order:

1. the setting `froglet.cli.path` (a path ending in `.dll` runs with `dotnet`); the folder's own value only in a
   trusted folder;
2. a managed CLI from a trusted historical checkout if it contains `Froglet.sln` and you consent;
3. `frog` on the PATH (VS Code's, then your login shell's).

For a native checkout, select the absolute path to the native executable or put it on the PATH.
Choose **VM** to run bytecode with an optional instruction limit. For example, from the repository root:

```bash
frog run Examples/Froglet/classes.flet --vm --max-instructions 1000000
```

Choose a parameterless function with `--entry`. A project manifest runs its startup file unless you
choose another root. Event dispatch and typed IL require Core or a historical .NET host.

### Run natively, or build for the web

Run also offers **Native (release)**, **Native (dev build)** and **Web**. They always go through the Froglet CLI,
even where the engine's Core runs VM and IL, because only `frog` has these backends:

- Native release runs `frog run <file> --native --release`. Clang optimizes the program at `-O2`.
  Choose the dev build for `--native --dev`. Later builds can reuse cached objects.
- Web is `frog build --target web <file>`: the file as a JavaScript module, in `build/web` beside it.

A project manifest runs from its folder, so frog runs its startup entry; the web build takes the startup file.
`froglet.runner.defaultMode` can preselect `native` or `web`.

## Debug a Froglet file or project

Press F5 in a `.flet` file to debug it on the Froglet VM: breakpoints (with conditions, hit counts and log
messages), step over/into/out, pause, the call stack with typed locals, expandable records, lists, maps and objects,
read-only watch and hover expressions (calls and assignments are refused), and a stop on uncaught runtime errors.
`Run > Add Configuration...` offers *Froglet: Debug the current file* and *Froglet: Debug a project*; a project runs
its manifest's startup entry after the module, like `frog run`.

The adapter is `frog debug` (the Froglet CLI). The extension finds it through `froglet.debug.adapterPath`, then
`FROGLET_DAP`, then `frog` (or the older `froglet`) on the PATH, then a repository build of `Tools/FrogCli`. A
debugging session always runs on the VM, never the IL or native C tier.

The native debug adapter supports the VM. Use the Run action for native and web builds.
Other launch backends require the legacy adapter. `test/e2e/run-debug-e2e.sh` checks the whole
path in a real VS Code and takes the screenshots used by `Docs/guide/debugging.html`.

## The graph beside the code (pond)

**Pond: Open Graph to the Side** (the graph button in a Froglet file's title bar, or the Command Palette) opens
Tadpole, the graph of [pond](../../Docs/froglet/pond-graph.md), in a panel beside the editor. It follows the active
editor and the cursor: by default it shows **the function under the cursor**, not the file. With the cursor in a
function's signature (or between two functions) the function sits in the middle, who calls it on the left and what it
calls on the right (one step out, two with the button of the bar); with the cursor in its body, its statements are
drawn with their control and data flow, the statement at the cursor lit and scrolled into view. The graph moves
smoothly from one function to the next and stays still while the cursor moves inside one. The panel's title names
the function (`Pond: shop > checkout`); in a narrow panel the bar keeps only its icons and the boxes stack from top to
bottom. The picker also offers the file's wires, the module and the project map, and the choice is kept for the
workspace. Clicking a box opens its file at its line. The panel takes the editor's colours and font.

When pond does not serve the editor page (an old pond, a page that is not installed) or the page says nothing for
six seconds, the panel says so, with the pond version, and a **Retry** button, instead of staying blank; the version
pond reports is in the Froglet output.

The extension starts one `pond view --serve --json --project <root>` per project, from your home folder, when the
panel first needs it, and stops it with VS Code, or five minutes after the panel closes. pond is found through
`froglet.pond.path` (a folder's own value only in a trusted folder, asked about once like the language server's),
`pond` on the PATH (or your login shell's), then `frog x pond` when the project declares the tool. When none is
there, the message offers **Install pond** (`frog tool install frogengine.pond` in a terminal) or says how to add it
to the project. pond is built on native code: the first time, frog asks you in a terminal the extension opens
(**Answer in a Terminal**); the extension never answers for you and never passes `--allow-native`.

- **Restricted Mode.** pond compiles the project, so it never starts in a folder you have not trusted, whichever pond
  was found; the panel says so and asks to trust the folder.
- **What the panel loads.** The webview loads only pond's page on `127.0.0.1` (reached through VS Code's port
  forwarding, so Remote-SSH and WSL work), under a Content-Security-Policy that allows nothing else. Every message
  from the page is checked (Editors/PondEmbed/protocol-v1): it can only ask to open a file, and the file must be
  inside the project and the workspace once links are resolved. Nothing from the page runs a command or opens a URL.
- The **Pond** output channel shows pond's log.

`test/e2e/run-pond-e2e.sh` runs the panel end to end in a real VS Code against a stand-in for pond.

## Folders you did not write (workspace trust)

Opening a folder never runs a program it chose (the audit is `Docs/froglet/security.md` in the Froglet repository). The
extension supports VS Code's Restricted Mode in a limited way:

- **Restricted Mode.** The folder's own values of `froglet.lsp.path`, `froglet.debug.adapterPath` and
  `froglet.cli.path` are ignored
  (they are `restrictedConfigurations`), a language server or CLI built inside the folder (`Tools/…/bin/…` beside a
  `Froglet.sln`) is not used, and Run and Debug are refused. The language server you installed (your user settings,
  `FROGLET_LSP`, the PATH, or the one bundled with the extension) still runs: it only reads files. The *Froglet
  Language Server* output says what was skipped.
- **Trusted folder.** A program the folder chose — a workspace value of one of those settings, or a build inside the
  folder — starts only after you say yes once in a dialog naming the exact command; the answer is kept in VS Code's
  global state for that folder and that program, never in the folder. *Use the installed one* falls back to your
  settings, the environment variable, the PATH or the bundled server. Trusting a folder restarts the language server.
- The language server starts from your home folder, never from the opened one, by its absolute path; empty or
  relative PATH entries are never searched.

## The language server

Open the folder containing `project.pad` to use project language patterns. Both
`languages` in the project and `match.patterns` in an installed workbench grammar
use paths relative to the consuming project.
For example, `old/report.temp` names one file, `old/*.temp` names files directly
inside `old`, and `old/**/*.temp` includes its subfolders too. A bare `report.temp`
names the file at the root. Paths cannot contain parent segments or absolute prefixes.

The client asks `froglet/documentLanguage` about each local plain text document.
The server resolves the file's own project, including nested projects and multi-root
windows. Saving `project.pad` or `language.json` rechecks open files. The client
only restores plain text for documents it switched to `froglet-workbench` itself.
Existing language modes and documents outside the open folders keep their mode.
For older servers without this request, the client can use relative patterns in a
single local folder. It skips these patterns in multi-root windows because the
language list does not identify their project.

A packaged extension carries the server (`server/FrogletLanguageServer.dll`, a portable build that `dotnet` runs on
every OS): installed from a `.vsix`, it works in any folder as soon as the **.NET 10 runtime** is installed. It is
the last candidate, so anything you installed or built comes first:

1. your **user** setting `froglet.lsp.path`: a launcher, `FrogletLanguageServer.dll` (run with `dotnet`), or the
   folder that holds them, such as a `dotnet publish -o` output;
2. the `FROGLET_LSP` variable;
3. `froglet-lsp`, then `FrogletLanguageServer` (the name `dotnet publish` gives its launcher) on the PATH, then on the
   login shell's PATH;
4. in a trusted froglet checkout, after you agree once, its build (`Tools/FrogletLanguageServer/bin/{Debug,Release}`);
5. the server bundled with the extension.

`dotnet` is looked for on the PATH, then in `DOTNET_ROOT` and the folders its installers use, and the server is
started by that absolute path. Before starting, the extension checks that the server's file exists and that `dotnet`
has the runtime the server's `runtimeconfig.json` asks for. When something is missing, the error says what, with
buttons: *Choose the Server...* (the path goes into your user settings and the server restarts), *Open Settings*,
*Get .NET*, and, in a trusted froglet checkout with nothing built, *Build the Server*
(`dotnet build Tools/FrogletLanguageServer -c Release` in a task, then a restart). **Froglet: Restart Language
Server** restarts it after you change something yourself.

## Source module root

Froglet resolves every source import from the entry file directory, including imports made transitively by another
module. Set `froglet.entryFile` to the entry script path relative to the workspace folder when the entry file is not
at the workspace root:

```json
{
  "froglet.entryFile": "Examples/Froglet/modules/main.flet"
}
```

When the setting is empty, the extension searches upward from the current file for the nearest directory containing
`main.flet` or `project.pad`; this makes `modules/game/math.flet` resolve as `game.math` beside
`modules/main.flet`, while a standalone entry beside a manifest receives that manifest's auto-includes. If neither
marker exists, it uses the workspace folder, or the file's directory for a loose file. Native paths from shared
metadata take precedence over source module paths with the same qualified name.

## Project auto-includes and startup

For a physical entry file, the extension discovers the nearest `project.pad` in its directory or a parent. The
manifest is line-oriented, accepts `#` comments and optional semicolons, and currently supports only registered native
modules:

```text
include std
include core;
startup Scripts/Game.flet function main
```

An existing manifest replaces the default list; without one, only `std` is automatic. In a `.flet` source,
`exclude core;` removes that automatic module for that file. An explicit import still works after exclusion.
There may be at most one startup declaration. Its `.flet` path is manifest-relative and cannot contain `.`/`..` or
escape the project. Valid targets are `root`, `function <identifier>`, and `event <qualified-name>`; malformed or
duplicate declarations produce FLET1505/FLET1506. Completion and Ctrl+Click resolve paths, functions, source events,
and native events from the workspace/interface registry.

## Native interface declarations

The extension ships generated copies of `std.fleti` and `core.fleti`. Go to Definition prefers a matching physical
declaration found in the workspace, then a file listed in `froglet.interfacePaths`, and otherwise uses the packaged
copy. Physical declarations provide native summaries, `@param` documentation, optional/variadic parameters, and
real-time/allocation status. Generated descriptors continue to drive completion, hover, and signature help if no
file can be read.
The extension also indexes deterministic source-generator output under `obj/Froglet/interfaces/*.fleti` and gives it
priority over shipped/canonical copies. The existing file watcher refreshes completions and diagnostics when those files
are created or rewritten after a design-time build.
The editor does not infer signatures from C# attributes. Shipped `.fleti` files and live host descriptors remain the
native API source of truth; generator declaration failures are represented by FROGGEN101-FROGGEN114. Generated native
types expose documented `native init(...)` constructor signatures; the `.fleti` declaration remains the navigation
and signature-help source of truth. Physical native signatures preserve `ref` parameters, including the required
call-site modifier and invariant scalar contract.

Additional native libraries can provide declarations in the workspace or configure explicit paths:

```json
{
  "froglet.interfacePaths": [
    "Libraries/audio.fleti",
    "/absolute/path/to/physics.fleti"
  ]
}
```

Native declarations are navigation targets, not rename targets.

## Collections and loops

List and Map literals support trailing commas and multiline formatting. Inferred or annotated receivers receive exact
member completion, hover, interface documentation, and active-parameter signature help. Editor diagnostics
conservatively mirror statically known type, argument, indexing, mutation, range, and real-time-safety failures.
Runtime-dependent missing keys and bounds remain the compiler/VM's responsibility.

`List<T>` is the only implemented generic type. Raw List declarations and literals infer `T`, and the extension
propagates it through `list[index]`, `removeAt`, `add(value: T)`, slices, and List loop items. Negative indexes count
from the end. Slices such as `values[:-1]` and `values[::-1]` preserve `List<T>`, allocate, and are rejected in
real-time callbacks.

`for (item in collection)` scopes a List item as `T` and a Map key as `Any`. `for (i in start..end)` scopes the item as
`Int`, uses an inclusive start and exclusive end, and supports a positive, negative, or default contextual `step`.
`step` remains a valid variable or event-parameter name elsewhere. Both loop forms are allocation-free and allowed in
real-time callbacks when their expressions are otherwise safe. `break` and `continue` are completed, highlighted, and
accepted inside `while`, collection `for`, and range `for`; editor diagnostics reject them outside a loop.

## Classes and constructors

Entry scripts can declare interfaces, abstract classes, and concrete classes. Classes support one base class through
`extends` and multiple implemented interfaces after `:`. Interfaces may inherit multiple interfaces and contain
bodyless method contracts. Abstract classes may contain bodyless `abstract fun` declarations. Completion and local
analysis include inherited fields/methods and respect base/interface assignability and dynamic dispatch. Interfaces
and abstract classes cannot be instantiated.

Concrete classes can declare literal mutable, `const`, `readonly`, and `private` field defaults, one typed
or dynamic `init` constructor, and instance methods. `const` fields are immutable after declaration. `readonly`
fields are writable only inside their declaring class, while `private` fields cannot be accessed outside it. Private
fields are omitted from generated C# wrappers; `const` and `readonly` wrapper properties are getter-only. The
extension adds declared class names to type and constructor completion, resolves `this`,
and offers class fields and methods for annotated or constructed receivers. Constructor completion, hover, signature
help, active parameters, and return inference use the indexed `init` parameters. Construction is marked as allocating
and unsafe in real-time callbacks; every constructor callable returns its declaring class, including unannotated
constructor parameters carried as `Any`. Constructor parameters are visible inside `init`; assigning `this.field` may
initialize a `readonly` field there, while every constant-field assignment is diagnosed. Fields are documented as
mutable or read-only; object equality and hashing are identity-based by default. Exact `toString(): String`,
`equals(other: ClassName): Bool`, and `hashCode(): Int` hooks opt into display/value behavior; `equals` and
`hashCode` must be declared together and drive equality, List searches, and Map key hashing. Type-first
fields preserve their optional `var` or explicit `const` modifier. Method real-time safety is shown as
compiler-validated because it depends on the transitive call graph.

Entry modules may export classes and explicitly typed globals as their C# interop contract. For example,
`export class Player` maps to `PlayerFlet`, while `export Player player = Player()` maps to `GetPlayer` on
`IFletRuntimeExports`. Imported source modules still export functions only; classes and globals are neither
importable nor re-exportable. Generated wrapper calls are allocation-aware, but the extension does not describe
host-invoked methods as certified real-time.

Source modules still do not import or export class/interface declarations. Multiple base classes, static members,
constructor overloads, and interface constructors are not supported.

## Nullable types and defaults

Nullable type suffixes are parsed recursively (`Int?`, `List<Int?>`, and `List<Int?>?`). A nullable value defaults to
`null`; numeric and Bool declarations default to zero/false, and List/Map declarations receive empty mutable values.
The editor accepts omitted initializers where the declared type is defaultable, while flagging untyped `var`, `const`,
and non-defaultable non-nullable declarations. `Any` remains non-nullable, so use `Any?` explicitly. `?.`, `??`, and
`??=` are not implemented.

## Build and test

The extension has no runtime or test dependencies beyond Node.js and VS Code:

```bash
cd Editors/VSCode
npm run generate
npm test
npm run check
```

Package a VSIX with `npm run package`. That command downloads or uses `@vscode/vsce`; normal development and tests
do not require it. It first publishes the language server into `server/` (`npm run bundle-server`, which needs the
.NET 10 SDK; arguments after `--` go to `dotnet publish`), so the `.vsix` carries it. An extension run from its
sources (F5) has no `server/` unless you run `npm run bundle-server` once. Press F5 from a VS Code workspace opened at `Editors/VSCode` to run an Extension Development Host.

## Extension architecture metadata

The shared metadata models four permission levels: declarative manifests/imports, runtime plugins, C# compiler
plugins, and explicitly authorized native plugins. Source `include module.path as alias` declarations describe API
availability; `use vendor.feature` activates an already installed and authorized feature manifest. `use` is not a
runtime call and never downloads or grants native/compiler permission. Generic `@Name(args)` syntax is parsed, but
annotation names, targets, docs, diagnostics, generators, syntax extensions, and registrations come only from active
manifests. The editor does not hard-code vendor annotation names or rewrite the Froglet grammar.
For editor-side completion and validation, installed manifests can be supplied through the
froglet.featureManifests setting; the extension does not discover JSON manifests automatically.

## Install in Visual Studio Code

1. Open the Extensions view.
2. Select the **...** menu and **Install from VSIX...**.
3. Choose the `.vsix` file from `Editors/VSCode/`.
4. Reload VS Code if prompted, then open a `.flet`, `.fleti`, or `project.pad` file.

The equivalent command-line installation is `code --install-extension path/to/froglet-language-0.9.0.vsix`.

## Current limits

Completion uses lightweight document and workspace scanners rather than compiler semantic data. They understand
generic annotations, lexical blocks, top-level functions, event/function/loop parameters, collection literals, supported
member chains, grouped/wildcard imports, exported functions, and initial entry-module classes. Module navigation
indexes `.flet` files below the configured entry
directory and hides private functions from other files. Rename supports direct function calls, imports, exports, and
recursion; it does not rename files or module path segments. Module diagnostics are conservative editor-side checks,
not a replacement for compiler diagnostics. Third-party `.fleti` files provide native import/type completion,
navigation, and documentation even when no generated descriptor is present. Class support intentionally excludes imports/exports,
inheritance, static members, constructor overloads,
`new`, and file/module rename. Untyped values remain `Any`, and member completion stays conservative. Casts, type
guards, typed Maps, user-defined generics, and String interpolation are intentionally excluded. Read-only native
properties reject assignment; writable native properties support direct, compound, and `ref` assignment.
Online package/download declarations are not defined and are not suggested. A source annotation without an active
authorized manifest is reported as `EXTENSION_ANNOTATION_INACTIVE`; feature manifests are supplied by the package
registry rather than guessed from annotation spelling.
The run action requires `dotnet` and either a discoverable `Core/Core.csproj` or the Froglet CLI. Whole-file Core
IL-preferred execution uses the visible Core VM fallback; named functions are unavailable for Core window projects in
both VM and IL. VM always uses exact instruction accounting; IL uses no budget unless safe or exact is selected. Native
signature help uses generated descriptors, including the exact `createSprite` optional parameters and legacy global APIs
whose sprite argument remains `Any`. Diagnostics intentionally avoid runtime-dependent List bounds, Map keys, indirect
collection mutation, and dynamic range types. Untyped parameters remain gradual `Any` values and do not receive
speculative operator diagnostics; statically impossible operands are still diagnosed. Ranges do not add range objects or
destructuring.

## Check the example corpus

From the repository root, run the direct protocol tests with the built Froglet executable.

```sh
python3 Tools/FrogCliSelfHost/tests/lsp_examples.py /path/to/frog --output /tmp/frog-lsp
```

The native release job runs this check on Linux. For a second pass in a real VS Code extension
host, install the extension dependencies and supply the editor executable. The host uses a temporary
profile. The probe reads the diagnostics and requests a completion at a known position in each source.

```sh
npm ci --prefix Editors/VSCode --omit=dev --ignore-scripts
python3 Tools/FrogCliSelfHost/tests/lsp_examples.py /path/to/frog --output /tmp/frog-lsp --code /path/to/code
```

On Windows, pass the path to `Code.exe` and use `frog.exe` or `frog-next.exe` as the server. Add `--lilyframe /path/to/LilyFrame` to include its documentation
and `--extras` for a separate survey of skipped examples and files without an example manifest.
Inspect `lsp.csv` and `vscode.jsonl` in the output directory. Success checks the requested suggestions
and error diagnostics. It does not certify every possible completion position or run the examples.

The direct check also edits each document in memory to request a member on a typed value.
The check in VS Code requests a keyword or an in-scope name in the original document.
The LSP selects the platform from the target header or filename and uses declared roles and
variants from the nearest manifest. For a role family, it checks the first concrete member.

For a trusted LilyFrame checkout, check the six server lessons in both languages in the layout
used by the exported projects. This runs the local API generator with Node and installs local
packages offline in temporary projects with the net, fs and ffi capabilities.

```sh
python3 -B Tools/FrogCliSelfHost/tests/lsp_lily_exports.py /path/to/frog /path/to/LilyFrame --output /tmp/lily-exports
```

The raw documentation scan keeps diagnostics on isolated desktop fragments and FrogLight
test scripts visible. The desktop sources also run through the LSP in `examples/LilyServerDemo`
when they match the copies in the documentation. See `assembled.csv` for the separate server checks.
