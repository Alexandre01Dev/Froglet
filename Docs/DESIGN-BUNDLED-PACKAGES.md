# Bundled packages: std and the language's own pieces are libraries like any other

Status: design of 2026-12-06, branch `feat/std-packages`. Waits for the user's answers to §12 before any code.
The user's request: « dans frogpkg on peut aussi ajouter même les trucs natifs. Std et tout ça et on met un tag
bundled. J'aimerais que tout soit en mode library même std », then « et tout ça faut le documenter ».

Decisions this design builds on (`DECISIONS.md`):

- **06/12, everything is a library, even std.** Each piece that ships with Froglet is a package: a `project.pad`,
  its capabilities, its documentation. The toolchain provides it (nothing to download); its version is Froglet's.
  Independent std versions are not decided.
- **05/12, `owner.name`.** A package is named `owner.name`, two segments, and the name is its import path.
  `std` and `froglet` are reserved to the language (branch `feat/owner-names`, `FletPackageNaming.LanguageOwners`).
- **05/12, `project.pad`**, the manifest as a block of Froglet syntax, data only.
- **05/12, `forbid`**, a project's refusal of capabilities, modules and packages (branch `feat/caps-forbid`).
- **05/12, packs** (branch `feat/packs`, `Docs/DESIGN-PACKS.md`) and **06/12, private dependencies** (in progress).
- **05/12, the frogpkg UI in fletx and MOSS** (branch `feat/frogpkg-ui`).

Nothing here changes what a program means: every import that compiles today compiles the same way, on every tier.
What changes is that each built-in piece gets a name, a manifest, a page and docs, and that every tool (compiler,
`frog`, the language server, frogpkg) reads the same list instead of its own copy.

## 1. Inventory: what ships with Froglet today

On `origin/main` (f33f345) nothing tells the compiler that `std.x` is special. A module is built in because the
host registers it, in one of three ways: a native module (`IFletModule`), a generated source module
(`IFletGeneratedModuleProvider`), or a feature handler. Each host has its own list (`Cli.CreateHost`,
`FrogletAnalyzer.NewBuilder` and `RegisteredByEveryHost`, `FletWebCompiler`, the debug adapter, the MCP runner, the
playground), and `FletHostBuilder.Build` adds seven generated modules whenever `std` is registered.

### 1.1 On main

| Module today | Proposed package | How it is used | Implementation, by tier | Capability | Contract, docs |
|---|---|---|---|---|---|
| `std` (prelude) | `std.core` (Q1) | implicit (auto-include `std`); `include std as s` | VM `StandardFletModule`; IL `IlStandardCalls`; C `CFunctionEmitter.Standard` + `froglet-rt*.h`; web `JsFunctionEmitter` + `froglet-lib.js` | none | `Froglet/Interfaces/std.fleti` (+2 editor copies); spec §13, §10.1, §10.3; `Docs/collections.md` |
| `std.sync` | `std.sync` | `import std.sync.{…}` | Froglet source `Sync/sync.flet`, every tier that takes its constructs | none | spec §10.2 |
| `std.actors` | `std.actors` | import | Froglet source `actors.flet` | none | spec §10.4; `Examples/Froglet/actors` |
| `std.streams` | `std.streams` | import | Froglet source `streams.flet` | none | spec §10.5 |
| `std.workers` | `std.workers` | import (`Worker`, `WorkerChannel` are in the prelude) | Froglet source + VM/IL natives; C in a whole program (`froglet-rt-workers.h`) | none | spec §10.6; `Examples/Froglet/workers` |
| `std.parallel` | `std.parallel` | `include std.parallel as parallel` | Froglet source over `Worker`/`WorkerChannel`; C in a whole program, over the native workers (not yet `map` over a `List<Int>`: FLETC1510) | none | spec §10.6.1; `Examples/Froglet/workers/parallel_map.flet` |
| `std.platform` | `std.platform` | `include std.platform as platform` | generated per target over hidden `nativeplatform` / `webplatform` | none | spec §15.3; `Docs/froglet/platforms.md`, `web.md` |
| `std.memory` | `std.memory` | include | generated per target over hidden `nativememory` | none | `Docs/froglet/memory.md`; spec §2.7 |
| `std.permissions` | `std.permissions` | include | generated (desktop stub) | none | spec §15.4; `Docs/froglet/platforms.md` |
| `std.dom` | `std.dom` | `include std.dom` | VM/IL natives (fail FLET3301 outside a page); C `FletCDom`; web `JsPageNatives` | none | `Docs/froglet/dom.md`, `c-abi.md` |
| `std.json` | `std.json` | include | VM/IL natives; C `FletCDom`; web | none | `Docs/froglet/json.md` |
| `std.trace` | `std.trace` | include | VM/IL; C; web | none | spec §13.6 |
| `std.process` | `std.process` | include | VM/IL; refused in C; not on web | `process` | spec §15.4.8; `Docs/froglet/platforms.md` |
| `http` | `std.http` (Q2) | `include http` | VM/IL (`HttpFletModule`), native programs (`fletllvm-http.h`); not C, not web | `net` | `Froglet/Interfaces/http.fleti` (+2 copies); `Examples/Froglet/web_server` |
| `fory` | `std.fory` (Q2) | `include fory` | VM/IL (`Froglet.Fory`); refused in C | none | `fory.fleti`; `Froglet.Fory/README.md`; spec §14.7 |
| `codec` | `std.codec` (Q2) | `include codec` | VM/IL (`Froglet.Fory/Codecs`) | none | `codec.fleti` |
| lowering handlers `froglet.lowering.lazyInstance`, `froglet.lowering.generateEquality` | `froglet.lowering` | used by language-feature packages (`features { … }`), never imported | C# `FletLoweringHandlers` | none | spec §15.1 |
| `.fgram` languages (`WorkbenchSourceModuleProvider`, on main since 1faa9c3; `frog lower`, the language server) | `froglet.workbench` | a project's own small languages, lowered to Froglet | C# `Froglet.Workbench` | none | `Docs/DESIGN-LANG-WORKBENCH.md` |

Hidden helpers (`nativeplatform`, `nativememory`, `webplatform`) become **internal modules** of `std.platform` and
`std.memory`: listed in their manifest, not shown as packages, not importable by name once the alias period of §4.3
ends (they are includable today, by accident).

### 1.2 On branches, each gets its folder when it lands

| Branch | Pieces | Proposed packages |
|---|---|---|
| `feat/fletx-moss` | `.fletx` markup; MOSS provider (`include "app.moss" as s`, needs LilyFrame); `std.ui` (Froglet over std.dom); `std.system` (new capability `system`) | `froglet.fletx`, `froglet.moss`, `std.ui`, `std.system` |
| `feat/caps-grants`, `feat/caps-fletmod` | `std.fs` (`fs`), `std.env` (`env`); runtime grants | `std.fs`, `std.env` |
| `feat/froglet-tracy` | Tracy behind `std.trace` in C | part of `std.trace` (its C tier) |

### 1.3 Not bundled

- `Froglet.Gpu` (`use frog.gpu`, the `gpu` module): it lives in this repository but `frog` does not reference it;
  only its tests host it. It becomes `froglet.gpu` the day `frog` ships it (Q5).
- Host contracts that belong to another product: `EngineContracts/core.fleti` and `studio.fleti` (FrogEngine and
  FrogStudio hosts), the playground's `io` (`readLine`). Their host owns them (Q6).
- `Packages/*` (`byte_buffer` … `paged_queue`, `file_storage`, `frog_memory`): already real registry packages,
  becoming `frogengine.<name>` with the owner-names migration.
- `Froglet.Generators` (the C# SDK) and `Froglet.Js` (a backend): tools, not something a program imports.

## 2. A bundled package on disk

Every bundled package has one folder under `Bundled/` at the repository's root, laid out like any library:

```text
Bundled/
  std.dom/
    project.pad          the manifest (§3)
    README.md            the guide's first page
    docs/                frogdoc pages (index.md, events.md, …) and frogdoc.json when the order matters
    examples/            programs, each compiled by a test; marked `froglet run` blocks are runnable on frogpkg
    interfaces/dom.fleti the contract: moved here from Froglet/Interfaces (or generated from the host and checked)
  std.sync/
    project.pad
    README.md
    sync.flet            the Froglet source itself, moved from Froglet/StandardLibrary/Sync
    docs/ examples/
```

- **One source of truth.** The `.flet` sources of `std.sync`, `std.actors`, `std.streams`, `std.workers` (and
  `std.ui` later) move into their package folder: they are ordinary Froglet libraries. The C# provider keeps serving
  them as embedded resources, built from the new path. The `.fleti` contracts move too; the copies under
  `Editors/VSCode/interfaces` and the JetBrains resources are generated from `Bundled/` (the generator exists:
  `Editors/Language/generate.mjs`) and a test keeps them equal.
- **The C# and C code does not move.** A package's natives stay in `Froglet/StandardLibrary`, `Froglet/Native`,
  `Froglet.Fory`, `Froglet.Js`: the manifest names them (§3).
- **The catalog.** At build time every `Bundled/*` folder is embedded in `Froglet.dll` as resources (manifests,
  contracts, sources, docs, examples; a few hundred KB of text). `FletBundledCatalog` reads them once, so the
  compiler, `frog`, the language server and the registry tools all see the same list, with no path to find at run
  time and nothing to install beside `frog`. The native `frog` of the self-hosting plan embeds the same files.

## 3. The manifest

A bundled package's `project.pad` is the project block, with keys only `std` and `froglet` may use (as built in
phase 1, `FletBundledManifestReader`):

```flet
project std.platform {
    bundled
    description = "What the build of the program runs on, so one source builds for every target"
    license     = "Froglet"                  // the toolchain's licence (LICENSE at the root)
    modules       std.platform
    internal      nativeplatform, webplatform
    implementation {
        generated = "Froglet.StandardLibrary.Platform.StandardPlatformModule"
        module    = ["Froglet.StandardLibrary.Platform.NativePlatformModule", "Froglet.Js.Web.WebPlatformModule"]
    }
}
```

```flet
project std.http {
    bundled
    description = "A small HTTP/1.1 server whose routes are Froglet functions"
    license     = "Froglet"
    capabilities  net
    modules       std.http
    aliases       http                       // the import path of before (§4.3), from phase 2
    implementation { module = "Froglet.StandardLibrary.Http.HttpFletModule" }
}
```

- **`bundled`** says the toolchain provides the package. There is no `version` and no `froglet` key: both are the
  toolchain's (§5). Also refused, each with its reason: `dependencies`, `native`, `startup`, `upstream`, `registry`,
  `include`, `features`, `forbid`. `frog publish` and the registry refuse `bundled` from any other owner, and refuse
  to publish a manifest that has it at all.
- **`kind`**: `library` (the default), `syntax` (a source-module provider, a grammar), `feature` (lowering handlers).
  A library lists at least one module.
- **`modules`** lists the module paths a program imports or includes; **`internal`** the ones the package uses
  itself; **`aliases`** older paths of its one module (a package with aliases lists exactly one). A module is claimed by one package only.
- **`implementation`** names the C# types behind the package, by role: `module` (`IFletModule`, the natives the VM
  and typed IL call), `generated` (`IFletGeneratedModuleProvider`, Froglet source served as a module), `provider`
  (`IFletSourceModuleProvider`) and `lowering` (`IFletLoweringHandler`); a role takes one type or a list. These names
  are data: nothing is loaded from a manifest. The catalog test checks them against the assemblies that ship (§9).
- **Where a package runs** (« Runs on: VM, typed IL, native C, web ») is not written by hand: phase 3 adds a `tiers`
  key checked by compiling the package's examples on each tier it claims.
  *As built (06/12):* the key exists (`tiers vm, il, c, web`, `FletBundledTiers`), is read, and is shown by frogpkg
  ("Compiles to"), the v2 API, `frog doc` and `frog bundled export`. It is written for the fourteen packages whose tiers
  §1.1 or its source states (std.core, dom, json, trace, platform, math: all four; std.http, fory, codec, process,
  workers: vm and il; std.sync, actors, streams: vm, since typed IL and C leave async code to it, spec §10.1);
  the others say "not stated yet". Nothing checks it against compiled examples yet: there are no examples yet.
- **`capabilities`** and **`platforms`** are the existing keys. Today the truth is `FletModuleInfo.Capability` and
  `Platforms` in C#; the test requires the manifest to say the same, so the C# value can never drift from the page.
- Also read: `description`, `license` (both required) and `keywords`.
## 4. The compiler, the checker and `frog`

### 4.1 Finding a bundled package

Resolution keeps its order (`SourceModuleGraph.ResolveImport`: native module, generated module, project file,
installed package). Hosts still register the modules they provide; the catalog adds what the compiler did not know:

- **Which package a module belongs to**, for diagnostics, docs links, `forbid package`, and the language server.
- **Visibility.** A bundled package is visible to every module, the project's and every package's, without a
  `dependencies` line: FLET1734 never applies to it. That is today's behaviour for `std.*`, now stated.
- **A bundled package the host does not provide.** `include std.process` in a host that does not register it
  (the language server today, the web build) is FLET1504 « auto-include not registered » or an unknown module.
  With the catalog it becomes one message: « std.process ships with Froglet but runs on VM and typed IL only; this
  build targets web ».
- **The hard-coded lists go.** `Cli.CreateHost`, `FrogletAnalyzer.NewBuilder` / `RegisteredByEveryHost`, the web
  compiler's list and `FletHostBuilder`'s « if std then add seven modules » are rebuilt from the catalog
  (`FletHostBuilder.AddBundled(target)`), so a new std package is one folder and one C# class, not six edits.
- **Shadowing stays as today.** A native or generated module wins over a file `std/x.flet` of the project, and no
  package can be named `std.x` (reserved owner). A project file named like a bundled module gets a warning.

### 4.2 Imports keep working unchanged

`import std.sync.{Mutex}`, `include std.dom`, the implicit prelude: identical. The prelude package (`std.core`, Q1)
keeps its module path `std` and stays auto-included; it is the one package whose import path is not its name, and
its page says so (`std` is the module every file includes, `std.core` the package that holds it).

### 4.3 Renamed modules and aliases

`http`, `fory` and `codec` have no owner. They become `std.http`, `std.fory`, `std.codec` (Q2); the old paths stay
**aliases** declared in the manifest (`aliases http`), resolved to the same module, with no warning for now (the
owner-names migration keeps old package names the same way). `frog migrate` rewrites `include http` to
`include std.http` when asked. A forbid, a capability error or a docs link names the package (`std.http`).
Done in phase 2: the host keeps an alias when it registers the module and nothing of the alias's own name
(`FletHost.CanonicalModuleName`); `alias.f` is the module's own function; a file's `exclude` and a feature's required
modules match either path;
FLET1736 names `std.http` and quotes the manifest's `include http` line as written.

### 4.4 `frog add`, `remove`, `search`, `doc`

```text
$ frog add std.ui
std.ui ships with Froglet 0.1.0: nothing to install, `import std.ui` works in every project.
  capabilities: none   runs on: VM, typed IL, native C, web
  docs: frog doc std.ui   (or http://192.168.0.81:8790/packages/std.ui)
```

- `frog add std.x` changes nothing and exits 0 (Q3); `frog add std.nope` says no such bundled package and lists
  the near names. A project that forbids it gets the forbid message instead (§6).
- `frog remove std.x`: « std.x ships with Froglet and is not a dependency; forbid it with `forbid package std.x` ».
- A `dependencies` entry naming `std.*` or `froglet.*` (written by hand) is an error with a quick fix that removes
  the line: the `froglet = "0.1"` key already says which toolchain the project needs. feat/owner-names does it
  (FLET1516 « `std` is reserved for the language itself », FletPackageNaming.LanguageOwners); this lot does not.
- `frog search ui` lists matching bundled packages first, tagged `[bundled]`, from the local catalog (offline too).
- `frog doc std.dom` opens the package's docs from the catalog, offline; `frog bundled list` prints the catalog;
  `frog bundled export --out <dir>` writes the frogpkg import (§7).
- `frog.lock` never holds a bundled package: there is nothing to pin but the toolchain, which `froglet` pins.

## 5. Versions

A bundled package's version is the toolchain release's, `FrogVersion.Text` (« 0.1.0 », the `frog-v0.1.0` tag), not
the language version (`FletLanguageVersion`, « 0.1 »). One constant: the build stamps it into the catalog, and a test
checks it equals the release version the installers use (Q4). The registry keeps one entry per Froglet release that
was imported, so a page can show which release brought or changed a package. Independent std versions are not
decided; nothing here closes that door (a future `version` key in a bundled manifest would override the default).

## 6. Capabilities and `forbid`

- A bundled package declares its capabilities like any package (`std.http`: `net`; `std.process`: `process`;
  later `std.fs`: `fs`, `std.env`: `env`, `std.system`: `system`). The compile-time check (FLET1736) is unchanged:
  the importer is charged with what it reaches. A third-party package that includes `std.http` still needs
  `capabilities net` in its own manifest and the project's grant in `frog.lock`.
- A bundled package is trusted toolchain code: it holds no grant in the lock and asks for none.
- `forbid` (branch `feat/caps-forbid`): `forbid net` refuses `std.http`; `forbid module std.process` keeps working;
  **`forbid package std.process`** is now the same thing, and covers the package's aliases and internal modules
  (`forbid package std.http` also refuses `include http`). Messages name the package and its line of `project.pad`.
- `frog search` under a forbid shows a bundled package as « forbidden by line N of project.pad », like any package.
- Runtime grants (branch `feat/caps-grants`) are unchanged: `std.fs` and `std.env` check them at run time.

## 7. frogpkg

### 7.1 How the registry gets them

**Done in phase 4, simpler than planned below.** The registry runs on the same Froglet.dll as the toolchain of its
build, and that assembly embeds the catalog: `BundledPackages.Shipped` (Froglet.Registry) reads it, at
`FrogVersion.Text`. No export, no import command, no table: a redeploy shows the new release's packages. What this
leaves out, for later if wanted: older releases' pages (only the running release is shown). The plan below stays the
way to add release history.

*Docs, as built (06/12):* `/docs/std.x/0.1.0/` is the same frogdoc site as a published version's (README as first page,
API by module, search, `api.json`, `api.md`, `llms.txt`), rendered in memory from the catalog on first visit
(`BundledDocs`, through `DocBuilder.Render`, validated by `FrogDocPackage.ParseBundled`). The API comes from the
package's contracts (`.fleti`, read by `FrogDocModel.FromBundled`) and Froglet sources; for a module with neither in
its folder, from its implementation as the build has it: a `generated` type's Froglet source, a `module` type's
contract as `FletLibraryInterfaceGenerator` writes it. The AI pages say "Ships with Froglet" instead of an install line.

The toolchain publishes its bundled index at deploy; no one publishes a bundled package by hand.

1. `frog bundled export --out bundled-0.1.0/` writes `bundled.json` (format `frog-bundled/1`: the Froglet version, the
   source commit, and per package its name, kind, description, licence, capabilities, platforms, tiers, modules,
   aliases) and, per package, a frogdoc doc package (pages, `api.json` from its contract and sources, examples).
2. The LAN deploy (`deploy/frogpkg/lan/`), after installing a new registry build, runs
   `frogpkg admin bundled import bundled-0.1.0/` on the server. An admin command, not an HTTP route: there is no new
   way in from the network. The import refuses any name outside `std.*` / `froglet.*`, a version that is not the
   release's, and docs that fail the frogdoc checks (the same FD codes as a published package).
3. Re-importing the same release replaces it (a fix to the docs); an older release stays, read-only.

Storage: new tables `bundled_releases(froglet_version, source_commit, imported_at)` and
`bundled_packages(name, froglet_version, entry_json, readme, doc_status)`. Docs go to the same blobs
(`docs/{name}/{version}/…`), built by the same `DocBuilder` from a folder instead of an archive. Bundled packages never
enter `packages` / `versions`, so nothing that assumes an archive (downloads, mirror jobs, sizes, SHA-256,
signatures, yanks, dependents) ever sees one.

### 7.2 Protocol

- **v1** (what `frog` installs from) never lists them: `GET /v1/packages/std.ui` answers 404 with
  `{"error": "bundled", "froglet": "0.1.0"}`, so a new `frog` explains and an old one fails as it does today (old
  clients already refuse the dotted name locally). The `.zip` route is 404. `PUT` is refused (reserved owner).
- **v2** shows them: `/api/v2/packages/std.ui` gives `bundled: true`, `owner: "std"`, `kind`, and per Froglet release
  its capabilities, platforms, tiers, modules, aliases and docs status; `/api/v2/search` returns them with
  `bundled: true`; `/api/v2/owners/std` and `/api/v2/owners/froglet` list them; `/api/v2/bundled` gives the current
  release's list.
- Runnable examples: a bundled package with no capability is runnable in the playground (which hosts std), with the
  same rule as other packages (`FrogRunnableWorkspace.WhyNotRunnable`).
- **As built (phase 4):** v1's 404 body is `{"error": "<a sentence>", "bundled": true|false, "froglet": "0.1.0"}`
  for every `std.*` / `froglet.*` name, shipped or not (frog shows the sentence; `bundled` says which). v2's entry has
  no per-release list (one release is shown) and adds `include` (null when there is no line to write) and `page`.
  `/api/v2/search` lists the matching bundled packages first; `/v1/search` never does. Not done: runnable examples.

### 7.3 The pages

- Search results and cards: a `bundled` badge, the owner `std` or `froglet` (its avatar), no download count.
- Package page: in place of `frog add …`, a box « Ships with Froglet 0.1.0 — nothing to install » with the import
  line (`include std.dom`); the meta card shows capabilities, platforms, « Runs on », licence, the source folder on
  the forge, the aliases; the tabs are readme, docs, API, examples, versions (the Froglet releases that carried it).
  No size, SHA-256, signature, yank or dependents.
- Owner pages `std` and `froglet`: « Provided by the Froglet toolchain », the list of their packages.
- The UI is the `.fletx` + MOSS site of `feat/frogpkg-ui`, not on main yet. Phase 5 adds the model fields
  (`SiteModels`) and the markup once that branch is on main, after asking its session; until then the API (phase 4)
  is enough to check everything.
- **As built (phase 5, `feat/std-registry`):** cards carry the badge (pill tone `pre`) and « Ships with Froglet
  0.1.0 » in place of downloads and age; the home page shows six (std libraries first) and links to `/bundled`
  (all of them); search and suggestions list them first; `/packages/std.x` (`ui/bundled.fletx`) has the notice, the
  include line with a copy button, the Readme and Code tabs, and a side card (ships with, capabilities, runs on,
  modules, « also imported as », licence, owner, keywords); `/users/std` and `/users/froglet` list their packages.
  Not yet: docs, API and examples tabs (phase 3), versions (one release), the source folder link.

## 8. Packs, owner names, private dependencies, the workbench

- **Packs**: a member named `std.*` / `froglet.*` is refused at `frog publish` and by the registry (« std.ui ships
  with Froglet; packs only bring registry packages »). No pack is owned by `std` or `froglet`.
- **Owner names**: `std` and `froglet` stay reserved for everyone, admins included (`LanguageOwners`); the registry's
  older reservations (`std`, `http`, `dom`, `froglet` in `RegistryOptions.ReservedNames`) stay as they are. The
  bundled check uses `FletPackageNaming` once `feat/owner-names` is on main; before that, phase 2 waits for it.
- **Private dependencies**: a per-package `registry` or a folder dependency naming `std.*` / `froglet.*` is refused
  with the same message as a `dependencies` line.
- **Language workbench and syntaxes**: `froglet.fletx`, `froglet.moss` and `froglet.workbench` are packages of kind
  `froglet-syntax`: their page says which file extension or `use syntax` they bring and links their grammar. A
  third-party syntax package (a `.fgram` from the registry) keeps its own owner; only the built-in ones are bundled.

## 9. Tests that keep it true

- **Catalog**: every `Bundled/*` manifest parses; its name is `std.*` / `froglet.*`; every module of every Froglet
  host (all `IFletModule`s and generated providers in the shipped assemblies, found by reflection as the capability
  guard test does) is claimed by exactly one package; every claimed module exists; capabilities and platforms equal
  the C#; every `implementation` type exists; the editor `.fleti` copies equal `Bundled/`.
- **Docs**: each package has a README, valid frogdoc (`FrogDocPackage` rules), at least one example, and every
  example compiles on the tiers the package claims (a marked output must match).
- **Compiler and CLI**: imports unchanged (the existing suites pass untouched), aliases, the « not on this tier »
  message, `frog add/remove/search/doc` on bundled names, `dependencies` refusal, `forbid package std.x` with aliases.
- **Registry** (class A: the registry and capabilities): import refuses foreign owners, bad versions, bad docs;
  v1 never lists or serves a bundled package; publish of `std.*` refused; v2 and search show them; hostile
  `bundled.json` (sizes, names, paths) refused. Mutants on the new code before merge; independent review after.

## 10. Documentation for users

- Each bundled package's own pages (`README.md`, `docs/`, examples) are its user guide, shown by frogpkg and by
  `frog doc`. The current guides move into them: `Docs/froglet/dom.md` → `Bundled/std.dom/docs/`, `json.md`,
  `memory.md`, `platforms.md` (split between std.platform, std.permissions, std.process), `gpu.md` later; each old
  file keeps a one-line pointer. `FROGLET_SPEC.md` stays the normative text; package pages link its sections.
- `api.json` comes from the contracts (`.fleti`) for native modules and from the sources for Froglet ones, through
  the frog-docs model (`frog-docs-model/1`) as for any package.
- frog-docs repository (its own branch): a page `docs/froglet/03-std-and-bundled-packages.md` saying that std and
  the built-in pieces are packages, what `bundled` means, how imports, capabilities and `forbid` work for them, and
  what `frog add std.x` answers.
- `Docs/PACKAGES.md` (a « Bundled packages » section) and `Docs/FROGPKG.md` (the import command, the v1/v2 rules).

## 11. Phases

Each phase is its own commits on `feat/std-packages` (or a follow-up branch from main), tests per phase, runs under
five minutes where possible (the module's suite; heavy suites and mutants on the agents VM).

1. **Bundle and catalog, no behaviour change.** `Bundled/` folders for every module on main, manifests, contracts
   and Froglet sources moved, `FletBundledCatalog`, the catalog tests of §9, editor copies generated.
2. **Compiler, CLI, language server.** Hosts built from the catalog; aliases (`std.http`…); the « not on this tier »
   message; bundled visibility stated; `frog add/remove/search/doc/bundled`; `dependencies` refusal. Needs
   `feat/owner-names` on main; the forbid part needs `feat/caps-forbid`, the packs part `feat/packs`.
3. **Docs.** Pages and examples for every bundled package, guides moved, `api.json` from contracts,
   `frog bundled export`; the frog-docs page.
4. **Registry.** Tables, `frogpkg admin bundled import`, v1/v2 rules, search, owner pages' data; class A tests,
   mutants, then the independent review after merge.
5. **Pages.** Badge, « Ships with Froglet », tabs, owner pages, in fletx + MOSS, after `feat/frogpkg-ui` is on main.
6. **Deploy.** The LAN deploy script runs the import; the coordinator (or the frogpkg-live session) redeploys.

Branch pieces (§1.2): when `feat/fletx-moss` or `feat/caps-grants` reaches main (and `std.lang` when it exists), the catalog
test fails until its modules have a `Bundled/` folder; I add them (or their session does, with this document as the
recipe).

## 12. Open questions (each with its default)

| # | Question | Default |
|---|---|---|
| Q1 | The prelude package's name (its module path stays `std`) | `std.core` (others: `std.prelude`, `std.base`) |
| Q2 | `http`, `fory`, `codec` become `std.http`, `std.fory`, `std.codec`; old paths kept as aliases | yes, aliases without a warning for now |
| Q3 | `frog add std.ui`: does nothing and explains, or writes a `std.ui = "bundled"` line for the reader | does nothing, explains |
| Q4 | The version shown: Froglet's release (`0.1.0`) or the language's (`0.1`) | the release, « Ships with Froglet 0.1.0 » |
| Q5 | `frog.gpu` is in the repo but `frog` does not ship it: list it now as `froglet.gpu`, or when `frog` ships it | when `frog` ships it |
| Q6 | Host contracts of other products (FrogEngine `core`, FrogStudio `studio`, playground `io`) | not bundled; their products publish them |
| Q7 | frogpkg keeps every imported Froglet release's docs (a version selector), or only the latest | keep every release |
| Q8 | Licence shown for bundled packages: Froglet's (the root LICENSE, « all rights reserved » today) | Froglet's licence, linked |
