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
