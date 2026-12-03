# Parité — ce que les greffons savent faire, ce que le serveur couvre

**Ce document est le préalable obligatoire à toute suppression de code.** La règle du chantier :
dresser d'abord la liste de ce que chaque greffon sait faire aujourd'hui, vérifier que le
serveur couvre chaque point, et **seulement ensuite** retirer l'indexation maison. Une
fonctionnalité perdue au passage est une régression, pas une simplification.

Relevé le 2026-07-29 sur `Editors/VSCode` (version 0.9.0), `Editors/JetBrains` (0.9.0) et le
serveur `froglet-lsp` 0.1.0.

> **État : parité atteinte, suppression faite.** Les trois points qui bloquaient — définition,
> références et renommage **inter-fichiers** — sont résolus côté serveur par
> `Tools/FrogletLanguageServer/Workspace/WorkspaceIndex.cs`. Les deux greffons ont été migrés
> et leur indexation maison supprimée. Le détail est plus bas.
>
> Correction du 2026-12-03 (audit F05) : dans VS Code, la suppression n'avait retiré que les
> fournisseurs. Les 33 fonctions de `froglet-modules.js` qui les servaient (définition,
> références, renommage, complétion d'import, membres et contexte de classe) restaient,
> atteintes par les seuls tests ; elles sont retirées avec leurs cas de test. Le reste du fichier
> sert encore les actions de code (auto-import) et les diagnostics de projet.

---

## VS Code — inventaire de l'existant

L'extension pèse ~500 Ko de JavaScript : `froglet-modules.js` (153 Ko), `extension.js` (80 Ko),
`generated-language.js` (67 Ko), `froglet-symbols.js` (29 Ko), `froglet-type-diagnostics.js`
(31 Ko), `froglet-interfaces.js` (23 Ko), `froglet-collections.js` (24 Ko)… Tout cela **décrit
le langage Froglet une deuxième fois**.

### Fournisseurs enregistrés

| Fournisseur | Serveur | État |
|---|---|---|
| Diagnostics (`createDiagnosticCollection` ×2, vérificateur de types maison) | `publishDiagnostics` | ✅ **couvert** — et par le vrai compilateur |
| Complétion (×2) | `textDocument/completion` | ✅ **couvert** |
| Survol | `textDocument/hover` | ✅ **couvert** |
| Définition (×2) | `textDocument/definition` | ✅ **couvert**, y compris inter-fichiers |
| Aide à la signature | `textDocument/signatureHelp` | ✅ **couvert** |
| Références | `textDocument/references` | ✅ **couvert**, tout le projet |
| Renommage | `textDocument/rename` | ✅ **couvert**, édition multi-fichiers |
| Formatage | *(rien)* | ❌ **non couvert — délibérément** → **conservé dans le greffon** |
| Actions de code | *(rien)* | ❌ **non couvert** → **conservé dans le greffon** |

### Ce que le serveur ajoute et qu'aucun greffon n'avait

| Fonction | Greffons |
|---|---|
| Symboles du document (plan) | ❌ aucun |
| Coloration sémantique | ❌ aucun |
| Complétion des **entités de scène** | ❌ aucun |
| Complétion des **composants** et de leurs propriétés | ❌ aucun |
| Complétion des **chemins d'assets** | ❌ aucun |
| Diagnostic d'**asset manquant** (`FROG2001`) | ❌ aucun |

### Ce qui n'est pas du langage et **doit rester dans le greffon**

Ces points ne sont pas du ressort d'un serveur de langage et ne doivent **pas** être supprimés :

- la commande **`froglet.runFile`** et tous les réglages `froglet.runner.*` (mode VM/IL,
  fonction, événement, arguments, budgets d'instructions, taille de fenêtre…) ;
- les **grammaires TextMate** (`froglet`, `froglet-interface`, `froglet-project`) : elles
  colorent le fichier **avant** que le serveur ne réponde, et LSP n'a pas d'équivalent au
  chargement ;
- les **extraits** (snippets) et les **icônes**.

---

## Ce qui débloquait la suppression, et comment

Le relevé initial listait trois blocages. Deux ont été levés, le troisième est resté au greffon
en connaissance de cause.

**1 et 2 — définition, références et renommage inter-fichiers.** Résolus par
`Workspace/WorkspaceIndex.cs` : tous les `.flet` du projet sont analysés et interrogés, **les
tampons ouverts primant sur le disque**. Renommer un symbole utilisé dans un fichier modifié et
non sauvegardé le trouve quand même — un renommage qui lirait le disque laisserait cette
occurrence derrière lui et casserait le projet. `obj/`, `bin/` et `node_modules/` sont exclus :
« aller à la définition » n'a rien à faire dans une sortie de compilation.

Le fichier ouvert est interrogé **en premier** et gagne : un local qui masque un nom exporté est
l'intention de l'utilisateur, et sauter dans un autre fichier serait une réponse fausse avec
assurance.

Sept tests (`CrossFileTests.cs`) verrouillent l'ensemble, dont celui du tampon non sauvegardé et
celui de la sortie de compilation ignorée.

**3 — formatage.** Toujours non couvert par le serveur, **délibérément** : `FROGLET_SPEC.md` ne
définit aucun style canonique. Le formateur des deux greffons est donc **conservé**. C'est une
décision produit, elle appartient au propriétaire du dépôt, et rien n'a été retiré à sa place.

---

## Ce qui a été supprimé

### VS Code

| | Avant | Après |
|---|---|---|
| `src/extension.js` | 1817 lignes | **762 lignes** |
| Modules | 14 | **11** |

Supprimés : `froglet-type-diagnostics.js` (le vérificateur de types maison),
`froglet-language-service.js`, `froglet-collections.js`, plus 24 fonctions devenues mortes dans
`extension.js` et 51 tests qui les couvraient.

Fournisseurs retirés : complétion, survol, signature, définition, références, renommage,
diagnostics de module. **Conservés** : commande d'exécution et réglages `froglet.runner.*`,
grammaires TextMate, extraits, icônes, formatage, actions de code, et tout le langage
`froglet-project` (`.fletproj`), hors du sélecteur de documents du serveur.

### JetBrains

| | Avant | Après |
|---|---|---|
| Classes Java | 85 | **67** |
| Tests | 22 | **14** |

Supprimées : 18 classes (345 Ko) — les 7 annotateurs, le contributeur de complétion, l'info de
paramètres, le fournisseur de documentation, le contributeur de références, le fournisseur
d'usages, et les analyseurs qu'eux seuls utilisaient. Douze déclarations retirées de
`plugin.xml`.

**Conservés** : types de fichiers et `parserDefinition` (le PSI en dépend), coloration de repli,
commenter, brace matcher, formateur et style de code, tout le langage `FrogletProject`, le
`gotoDeclarationHandler` vers les liaisons C# (propre au moteur, pas au langage), les intentions,
les actions de génération et l'action d'exécution.

---

## JetBrains — décision d'API et migration

### La décision : **l'API LSP native de la plateforme**, pas LSP4IJ

Le prompt demandait d'évaluer **LSP4IJ** en premier, parce que la plateforme JetBrains ne
publie son API LSP que dans les IDE **payants**. Le fait décisif est dans
`Editors/JetBrains/build.gradle.kts` :

```kotlin
rider("2025.3")
```

Le greffon cible **Rider**, un IDE **commercial**. L'API `com.intellij.platform.lsp` y est donc
**disponible**, et LSP4IJ — qui existe précisément pour contourner son absence dans les
éditions Community — n'apporterait qu'une dépendance tierce supplémentaire.

**Décision** : utiliser `com.intellij.platform.lsp` (`LspServerSupportProvider`).

**Condition qui la renverserait**, à surveiller : si le greffon doit un jour viser IntelliJ IDEA
Community, PyCharm Community ou Android Studio, l'API native n'y est pas et **LSP4IJ redevient
le bon choix**. C'est la seule question à reposer, et elle se pose au moment où `sinceBuild` ou
la cible d'IDE change — pas avant.

### État : migré

`FrogletLspServerSupportProvider` déclare le serveur ; `FrogletLspServerLocator` le localise avec
**exactement la même règle** que les deux autres greffons. C'est la troisième implémentation
d'une même politique : les trois éditeurs n'ont aucun langage commun, donc la règle ne peut pas
être partagée en code — seul le comportement peut l'être, et une divergence signifierait le même
problème rapporté trois fois sous trois formes.

Preuve : `./gradlew test` → **86 tests, 0 échec** ; `./gradlew buildPlugin` produit
`froglet-jetbrains-0.9.0.zip`. Le SDK Rider 2025.3 est bien téléchargé et la compilation passe.

**Non prouvé** : aucune capture dans un Rider lancé. Cet environnement n'a pas d'affichage.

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
| `user` | any other `.fleti` — a source file of the workspace, such as a library author's own contract, or this repository's `Froglet/Interfaces/std.fleti` | **no** |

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
Debug Adapter Protocol on stdin/stdout and always driving the program on the bytecode VM. Each editor only needs a
DAP client pointed at it.

| Editor | State |
|---|---|
| VS Code | `contributes.debuggers` (type `froglet`), `contributes.breakpoints`, launch snippets, F5 on a `.flet` without `launch.json`, dotted-name hovers (`src/froglet-debug.js`). Verified end to end in VS Code 1.147 by `Editors/VSCode/test/e2e/run-debug-e2e.sh`. |
| Neovim | No plugin code: `nvim-dap` accepts any stdio adapter; the guide's Debugging page gives the configuration. Not verified here. |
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
"<file.flet>"}`. Neither path was verified in this environment, which has no JetBrains IDE session to drive.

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
