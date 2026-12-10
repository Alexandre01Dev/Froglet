# Froglet Language for JetBrains IDEs

This frontend-only IntelliJ Platform plugin supports `.flet` files in Rider and other compatible JetBrains IDEs.
It follows the syntax implemented by the current Froglet C# lexer and parser rather than advertising unfinished
design-target features.

## MOSS (`.moss`) status

The experimental `MOSS` file type is intended for typed MOSS: its permissive lexer recognizes same-line `tokens`,
`breakpoints` and `style name extends parent` headers, `/* ... */` comments, numbers, selectors, strings, URLs and
at-rules. Its flat PSI does not parse or validate either mode. To avoid consuming CSS custom-property values such as
`--raw: alpha // beta`, **typed `//` comments are not highlighted as comments**. MOSS highlighting can still mistake
valid CSS selectors like `style card { color:red }`, `tokens {}` and `breakpoints {}` for typed headers. It is not the
JetBrains CSS grammar; CSS properties and arbitrary CSS are only partially colored.

To edit **standard CSS** without MOSS heuristics, use the IDE's own `CSS` file type when available. In Rider, select
the file in Explorer and use **Find Action > Override File Type**, then choose `CSS`; **Revert File Type Override**
restores the pattern-based type. IntelliJ IDEA documents the same override in the Project view. Alternatively, in
**Settings > Editor > File Types**, remove `*.moss` from MOSS and add it to CSS to change the default association for
all matching files. The [Rider file-type documentation](https://www.jetbrains.com/help/rider/Creating_and_Registering_File_Types.html)
describes both mechanisms. The installed Rider 2025.3 CSS plugin declares a `CSS` file type; availability varies by IDE
and enabled plugins. No new CSS plugin dependency is bundled here. Interactive override and highlighting have **not**
yet been verified in an IDE; the MOSS lexer and descriptor have unit tests only.

Changing file type changes editor services, not LilyFrame's build/host choice of historical typed MOSS versus standard
CSS web pass-through. CSS inspections belong to the IDE, not a MOSS validator. There is no MOSS semantic LSP, editor
formatter, or `.moss`-to-Froglet module provider; no Froglet lexer or providers run for `.moss`.

Implemented Froglet editor features:

- file type registration and a permissive PSI structure for groups and blocks;
- highlighting for implemented keywords, `null`, Boolean/number/string literals, canonical/native type names,
  comments, operators, punctuation, annotations, and invalid characters;
- line and block comment actions;
- brace matching for `{}`, `()`, and `[]`;
- four-space block indentation, continuation indentation for parentheses, and basic operator/punctuation spacing;
- completion for implemented keywords, canonical types, known `game.*` events, standard-library/Core globals,
  top-level functions (including forward declarations), typed parameters, globals, and visible local variables;
- PSI, formatting preservation, type completion, navigation, find usages, and rename for name-first declarations and
  all implemented type-first layouts: `Sprite player`, `var Sprite player`, and `const Sprite player`, including
  type-first class fields;
- generated native descriptors drive completion signatures, return-type inference, hover summaries and parameter
  documentation, and signature help with active-parameter highlighting; `createSprite` and legacy `Any` parameters
  therefore stay aligned with the Core host descriptors;
- `.fleti` native interface registration with generated-declaration read-only protection, declaration PSI,
  `///`/`@param` hover documentation, and navigation from native imports, calls, types, and known member receivers;
  packaged `std.fleti`/`core.fleti` declarations are used when workspace interfaces are unavailable;
- `import`/`export` parsing and highlighting, including simple, grouped (`module.{a, b}`), and wildcard
  (`module.*`) imports, native/source module-path and grouped-selection completion, and completion for exported source
  functions, including propagation of declared imported return types into member completion;
- completion discovers unimported Core functions and exported source functions, displays their module, and inserts an
  exact import when selected; native types remain globally available and never receive invalid generated imports;
- exact `project.pad` registration, highlighting, validation, registered-module completion, and navigation from
  `include <module>` to the preferred `.fleti`; the nearest parent manifest replaces the default `std` auto-include;
- module-scoped `exclude <module>` parsing, highlighting, completion, formatting preservation, and automatic-symbol
  filtering; explicit imports take priority and local functions shadow automatic names;
- cross-file navigation, find usages, and rename references for exported source functions; private functions remain
  visible only inside their declaring file;
- conservative module diagnostics for invalid or nested imports/exports, missing/private symbols, duplicate exports,
  grouped/wildcard conflicts, empty groups, source cycles, and executable top-level code in imported modules;
- undefined-call diagnostics with import quick fixes, known incompatible arithmetic errors, and constant-assignment
  errors; `Any` operands remain gradual and are diagnosed only when an incompatibility is statically provable;
- class and `this` syntax with PSI declarations for classes and fields, class names in type completion, allocating
  constructor completion, typed/untyped `init` parameter signatures, constructor signature help, and field/method
  completion for `this`, explicitly typed values, and values inferred from a constructor call;
- interfaces, abstract classes/methods, single `extends` inheritance, implemented/inherited interface lists,
  inherited member completion, hierarchy-aware assignability, and dynamic-dispatch-aware method resolution;
- entry `export class` and typed exported-global PSI/index support for `Froglet.Sdk`, generated `*Flet`/`Get*`
  names in completion and hover, and bidirectional navigation when Rider exposes `FrogletBindings.g.cs` through
  its generated-source index;
- `throw`, `try/catch`, the built-in `Error` type, and `runtime.error`; local catches handle explicit Froglet
  throws plus VM/native runtime failures, while `runtime.error` observes only uncaught errors;
- navigation, find usages, and rename for classes, fields, methods, constructor calls, type references, and direct
  member references where the receiver class can be determined;
- conservative class diagnostics for duplicate classes/members, unsupported class members, non-literal field
  defaults, unknown members, immutable `const` assignment, private access, external `readonly` writes/refs, invalid
  `const readonly` combinations, duplicate constructors, explicit constructor return values, and simple constructor
  arity/type mismatches;
- type-aware completion for the exact implemented `String` and `Sprite` members, including signatures and
  real-time/allocation status;
- `List`/`Map` literal and index parsing/highlighting, bracket matching, multiline and trailing-comma formatting,
  `List<T>` literal inference, element-aware member/loop/index completion, negative indexes, allocating slices,
  generated member completion with real-time flags, and conservative index/slice diagnostics;
- `for (item in collection)` parsing/highlighting/formatting, body-scoped `Any` item completion and navigation,
  statically known non-collection diagnostics, and conservative direct mutation-during-iteration diagnostics;
- integer range-loop PSI for inclusive-start/exclusive-end `start..end` and contextual `step amount`, `Int` item
  inference, zero-space range-operator formatting, contextual highlighting/completion, and static range diagnostics;
- `break`/`continue` keyword and statement PSI support with conservative FLET1222/FLET1223 placement diagnostics
  across nested `while`, collection `for`, and integer range `for` loops;
- `ref` parameters, explicit call-site modifiers, local aliases, writable `Sprite.x`/`Sprite.y` and List/Map index
  targets, invariant type checks, and all compound assignments (`+=`, `-=`, `*=`, `/=`, `%=`) on mutable bindings,
  Froglet fields, writable native properties, and collection indexes;
- context-sensitive live completion templates for functions, conditionals, both `for` forms, classes, constructors,
  events, and class value-method hooks; **Alt+Insert** inside a class offers a field-aware `init`, `toString`, the
  required `equals`/`hashCode` pair (or a missing companion), or all missing value hooks together;
- conservative `Add inferred type annotation` intentions for literal and `createSprite(...)` initializers.
- **Run Froglet File...** in the Run/editor context menus, with a VM/IL mode selector, an optional named function,
  repeatable scalar arguments, VM instruction/window options, and unchanged runner output in the Run console.

## Run a Froglet file

Open a physical `.flet` file and choose **Run > Run Froglet File...** or use the editor context menu. The dialog
discovers `Core/Core.csproj` in the file or project parent directories. VM mode supports Core scenes and events.
Enter an optional **Function** in VM or IL mode; arguments become available then, with one scalar `--arg` value per
line. VM function mode initializes the module, preserves globals, and applies the maximum-instruction budget
independently to initialization and invocation. It reports `VM (function)`, invocation timing, instructions, and the
result. Objects, Lists, Maps, and `ref` arguments require the public C# invocation API. Function mode rejects Core
window projects in both backends.

With no function, IL runs the whole file through one shared typed .NET IL module containing the initializer and event
handlers. Supported Core window scripts use IL dispatch for `game.start`, `game.update`, and `game.fixedUpdate`,
preserving globals, collections, and objects across callbacks; unsupported mixed VM/IL cases are reported explicitly.
Strict function IL never falls back. The **IL instruction budget** selector
defaults to **Off**, which generates no counter, wrapper, or checks and is recommended for performance. **Safe**
checks function entries and taken backward loop edges with low approximate overhead; **Exact** deterministically
counts reachable Froglet opcodes in basic-block batches with higher overhead. Both require a positive maximum,
produce `FLET5001` when exceeded, reset for every root invocation, and leave the runner's budget/result lines
unchanged. All 51 Froglet bytecode opcodes are IL-capable; remaining gaps are hot reload, source-mapped IL errors,
persistent caching, AOT emission, and stricter mixed VM/IL fallback policy.

## Projects you did not write

Opening a project never runs a program it chose ([`Docs/froglet/security.md`](../../Docs/froglet/security.md)). The
plugin starts the language server you installed — the `froglet.lsp.path` property, `FROGLET_LSP`, or `froglet-lsp` on
the PATH (absolute entries only) — with your home folder as its working directory, never the project. A server built
inside the project (`Tools/FrogletLanguageServer/bin/…` beside a `Froglet.sln`) is started only when you add
`-Dfroglet.lsp.allowRepositoryBuild=true` to the IDE's VM options; otherwise the IDE log says it was skipped.

## The graph beside the code (pond)

Froglet files (`.flet`, `.fletx`, `.fleti`, `project.pad`) open in a split editor, as Markdown files do: the code,
and Tadpole, the graph of [pond](../../Docs/froglet/pond-graph.md), beside it. The graph is hidden at first: the
layout buttons at the top right of the editor, or **Pond: Open Graph to the Side** (the editor's context menu, the
Tools menu, or Find Action), show it; the layout you chose last is the one the project's files open with. By default the
graph shows **the function under the cursor**, not the file: with the cursor in a function's signature (or between
two functions) the function sits in the middle, who calls it on the left and what it calls on the right; with the
cursor in its body, its statements are drawn with their control and data flow, the statement at the cursor lit. It
follows the cursor (150 ms after it stops moving). The page's own picker (Function, File, Module, Map) switches to the
file's wires, the module or the project map, and the choice is kept for the project. Clicking a box opens its file at
its line. The graph takes the IDE's colours (background, text, accent, border, muted) and font.

When pond does not serve the editor page (an old pond, a page that is not installed) or the page says nothing for six
seconds, the panel says so, with the pond version (`pond --version`, also in the IDE log) and the hint to update with
`frog tool install frogengine.pond`, and a **Retry** button that starts a fresh pond, instead of staying blank. (The graph is a tab of the split editor, which has no title of its own to name the function in, unlike VS Code's panel.)

The plugin starts one `pond view --serve --json --project <root>` per project root when a graph is first shown, from
your home folder, and stops it with the project, or five minutes after the last graph of that root closes. pond is
found through the `froglet.pond.path` property (`-Dfroglet.pond.path=…` in the IDE's VM options), `pond` on the PATH
(absolute entries only; never a `.cmd` or `.bat`), then `frog x pond` when the project declares the tool. When none
is there, the panel offers **Install pond** (`frog tool install frogengine.pond`, run in the Run tool window). pond
is built on native code: the first time, frog asks you, and the panel's **Answer in a Console** runs pond there so
that you can answer; the plugin never answers for you and never passes `--allow-native`.

- **Untrusted projects.** pond compiles the project, so it never starts in a project the IDE does not trust,
  whichever pond was found.
- **What the browser loads.** The graph is JCEF: the plugin serves its own small page at
  `http://froglet-host.localhost/shell.html` (from memory, nothing goes to the network) holding pond's page from
  `127.0.0.1` in a sandboxed frame; every other address is refused, and so are pop-ups. Every message from the page is
  checked (Editors/PondEmbed/protocol-v1): it can only ask to open a file, which must be inside the project and its
  content roots once links are resolved. Nothing from the page runs a command or opens a URL.
- An IDE whose runtime has no JCEF shows a message instead of the graph. pond's log is in the IDE log
  (`pond:` lines).

## Run natively, or build for the web

**Run Froglet File** offers VM, IL, Native (C, release), Native (C, dev build, -O1) and Web build. VM and IL run in the
engine's Core where a `Core/Core.csproj` is above the file; everything else, and VM/IL without Core, runs through the
Froglet CLI: `frog run <file> --vm|--il|--native [--dev]` or `frog build --target web <file>`. The CLI is the build of
`Tools/FrogCli` in the froglet checkout holding the file, else `frog` on the PATH, else `~/.frog/bin/frog`. A native
build (clang at -O2 can take a minute) shows as a background task in the status bar while the program's output goes to
the Run tool window; cancelling the task stops the build. A project manifest runs from its folder, so frog runs its
startup entry.

## Debug a Froglet file

The plugin ships no debug run configuration. Froglet's debugger is a Debug Adapter Protocol server
(`froglet debug`), and the plugin talks to its language server through the platform's LSP API, which has no DAP
client. `Editors/PARITY.md` (section "Debugging") explains the decision and what would change it; in short, a user
who also installs LSP4IJ can point its generic "Debug Adapter Protocol" run configuration at `froglet debug`.
VS Code debugs Froglet out of the box.

## Build and test

The plugin targets Rider/IntelliJ Platform build 253 and Java 21. To use an installed Rider and avoid downloading an
IDE distribution:

```bash
cd Editors/JetBrains
export JAVA_HOME="$HOME/Applications/Rider.app/Contents/jbr/Contents/Home"
./gradlew test buildPlugin -PlocalIdePath="$HOME/Applications/Rider.app"
```

Without `localIdePath`, the build downloads Rider 2025.3. Generated language metadata is checked as part of `check`.
Regenerate it after changing `Editors/Language/froglet-language.json`:

```bash
cd ../..
node Editors/Language/generate.mjs
```

The installable plugin archive is written under `Editors/JetBrains/build/distributions/`.

## Extension architecture metadata

The shared metadata models four permission levels: declarative manifests/imports, runtime plugins, C# compiler
plugins, and explicitly authorized native plugins. `include module.path as alias` declares API availability, while
`use vendor.feature` activates an installed and authorized feature manifest. `use` is declarative, never downloads
anything, and does not grant native or compiler permission. Generic `@Name(args)` syntax is accepted by the base
parser; annotation names and their targets/docs/diagnostics/generators/registrations must come from active manifests.
No vendor annotation names are hard-coded and extension metadata cannot rewrite the Froglet grammar.

## Install in Rider or IntelliJ IDEA

1. Open **Settings/Preferences > Plugins**.
2. Select the gear menu and **Install Plugin from Disk...**.
3. Choose the ZIP file from `Editors/JetBrains/build/distributions/` without extracting it.
4. Restart the IDE when prompted, then open a `.flet`, `.fleti`, or `project.pad` file.

## Nullable types and defaults

Nullable type suffixes are parsed recursively (`Int?`, `List<Int?>`, and `List<Int?>?`). A nullable value defaults to
`null`; numeric and Bool declarations default to zero/false, and List/Map declarations receive empty mutable values.
Omitted initializers are accepted for defaultable declared types; untyped `var`, `const`, and non-defaultable
non-nullable declarations are highlighted with the corresponding compiler diagnostic. `Any` remains non-nullable, so
use `Any?` explicitly. `?.`, `??`, and `??=` are not implemented.

## Current limits

The plugin does not call the C# compiler for live diagnostics, and the Froglet compiler remains authoritative.
The run action invokes the repository's standalone Core runner and therefore requires a discoverable
`Core/Core.csproj` plus the `dotnet` executable. It streams the runner console output without interpreting timing,
instruction, result, or cache lines. Whole-file IL-preferred Core scripts visibly fall back to the Core VM/window
path. Named VM/IL functions remain unavailable for Core window projects.
For each physical `.flet` file, project auto-includes use the nearest `project.pad` in its directory or a parent;
without one, only `std` is automatic. Because an IDE project does not currently declare which `.flet` file is the
runtime entry file, source imports use a
safe discovery heuristic: prefer an ancestor containing `main.flet`, then try ancestor directories up to the project
root. This preserves entry-directory anchoring for the conventional layout and transitive imports, but projects with
a differently named entry file and ambiguous duplicate module trees may require opening the entry directory as the
project root. Exact native qualified paths take precedence over source lookup.

Navigation and rename cover top-level Froglet functions, source import symbols, classes, and direct class-member
references with a known receiver. Native declarations navigate into a preferred workspace/build-output `.fleti`
file or the packaged interface fallback. The parser remains intentionally recovery-oriented, and editor diagnostics
are conservative rather than a replacement for compiler analysis.

Classes and interfaces are entry-module declarations. Classes support one base class through `extends`, multiple
implemented interfaces after `:`, inherited fields/methods, abstract classes, and abstract methods. Interfaces may
inherit multiple interfaces and declare bodyless method contracts. Concrete classes must implement every inherited
abstract contract; interface and abstract-class construction is diagnosed. Runtime calls dispatch against the
concrete object even when a value is typed as a base class or interface.

Concrete classes support mutable, `const`,
`readonly`, and `private` fields, literal field defaults, methods, `this`, and at most one `init` constructor with
typed or dynamic parameters. `const` fields are immutable after declaration. `readonly` fields are writable only
inside their declaring class, while `private` fields cannot be accessed outside it. Private fields are omitted from
generated C# wrappers; `const` and `readonly` wrapper properties are getter-only.
Constructors return `this` implicitly, carry the declaring class as their callable return type, accept bare `return`,
allow `readonly` field initialization, and are invoked as `ClassName(arguments)` without `new`. Instances use identity
behavior by default. Exact `toString(): String`,
`equals(other: ClassName): Bool`, and `hashCode(): Int` hooks opt into display and value behavior; `equals` and
`hashCode` must be declared together. The hooks drive printing, equality, List searches, and Map key hashing.
There are no constructor overloads, multiple base classes, static members, imported/exported classes or interfaces
in source modules, or imported type declarations. Entry classes and explicitly typed entry globals may be exported
for C# bindings.
Constructors are struck out by completion in real-time callbacks, but the plugin does not yet reproduce every compiler
real-time data-flow diagnostic.

Generated binding wrappers use the `Flet` suffix and exported-global accessors use the `Get` prefix. Navigation is
available when Rider exposes the virtual generated source or when `FrogletBindings.g.cs` is emitted physically. The
plugin does not run a background Froglet generator and does not label host-invoked generated methods as certified
real-time.
Native interfaces generated by the SDK under `obj/Froglet/interfaces/*.fleti` are indexed from the Rider project VFS
and take precedence over packaged declarations; live host descriptors remain the fallback for modules without a file.
The IDE does not inspect C# binding attributes for signatures; shipped `.fleti` files and live host descriptors remain
the authoritative native API metadata. Generator declaration failures are surfaced as FROGGEN101-FROGGEN114. Generated
native types expose documented `native init(...)` constructor signatures; the `.fleti` declaration remains the
navigation and parameter-info source of truth. Physical native signatures preserve `ref` parameter modifiers and show
the required call-site contract in completion and parameter info.

Untyped values that cannot be traced to literals, known calls, or class constructor calls remain `Any`.
Casts, type guards, typed Maps, user-defined generics, import aliases, re-exports, online package dependencies,
qualified calls,
String interpolation,
and assignment to read-only native properties are not supported. Writable native properties support direct,
compound, and `ref` assignment. Signature help covers generated native functions and class constructors plus local
source functions, including `ref` modifiers. Inline parameter-name hints and complete
editor-side reproduction of compiler `FLET1216` argument
diagnostics remain future milestones.

`List<T>` propagates `T` through indexing, `removeAt`, `add`, slices, and List loop items; raw List literals infer a
common element type. Map keys remain `Any`. Negative indexes count from the end, while slices preserve `List<T>` and
are marked allocating and unavailable in real-time callbacks. Integer range-loop items are inferred as `Int`.
Both forms of iteration are allocation-free and remain available in
real-time callbacks when their expressions are safe. Range starts are inclusive, ends are exclusive, and explicit
positive or negative steps are supported. `step` remains an ordinary identifier outside that exact range position.
Editor diagnostics avoid speculative missing-Map-key and dynamic bounds warnings; runtime `FLET2005` and
`FLET2501`–`FLET2506` diagnostics remain authoritative after aliases, dynamic calls, and mutations the editor cannot
prove. Generic ranges are not implemented or suggested. Loop control targets the innermost active loop; `continue`
resumes at the condition for `while` and at the increment step for both `for` forms.
