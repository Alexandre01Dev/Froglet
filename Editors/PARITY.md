# Parité — ce que les greffons savent faire, ce que le serveur couvre

**Ce document est le préalable obligatoire à toute suppression de code.** La règle du chantier :
dresser d'abord la liste de ce que chaque greffon sait faire aujourd'hui, vérifier que le
serveur couvre chaque point, et **seulement ensuite** retirer l'indexation maison. Une
fonctionnalité perdue au passage est une régression, pas une simplification.

Relevé le 2026-07-29 sur `Editors/VSCode` (version 0.9.0) et le serveur `froglet-lsp` 0.1.0.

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
| Définition (×2) | `textDocument/definition` | ⚠️ **partiel** — le serveur ne sort pas du fichier |
| Aide à la signature | `textDocument/signatureHelp` | ✅ **couvert** |
| Références | `textDocument/references` | ⚠️ **partiel** — fichier courant seulement |
| Renommage | `textDocument/rename` | ⚠️ **partiel** — fichier courant, par nom |
| Formatage | *(rien)* | ❌ **non couvert — délibérément** |
| Actions de code | *(rien)* | ❌ **non couvert** |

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

## Verdict : ce qui bloque la suppression

**Trois points bloquent encore le retrait de l'indexation maison.**

1. **Aller-à-la-définition et références inter-fichiers.** Le greffon indexe le projet entier ;
   le serveur ne résout que dans le fichier ouvert. C'est une **régression réelle** pour
   quiconque travaille sur plusieurs modules.
2. **Renommage inter-fichiers**, même cause.
3. **Formatage.** Le greffon en fournit un, le serveur non — délibérément, `FROGLET_SPEC.md` ne
   définissant aucun style canonique. Retirer le formateur existant serait une perte pour ses
   utilisateurs : c'est une **décision produit**, pas une décision technique, et elle appartient
   au propriétaire du dépôt.

**Décision, conforme à la règle de non-régression** : le client LSP est ajouté et devient la
source des diagnostics, de la complétion, du survol, de la signature, des symboles et de la
coloration sémantique. **L'indexation maison n'est pas supprimée** ; elle reste disponible pour
les trois points ci-dessus, derrière un réglage.

La suppression pourra se faire quand le serveur saura résoudre les symboles à travers le graphe
de modules **depuis les tampons ouverts** — le même chantier que la résolution des imports non
sauvegardés, déjà listé dans `LSP_SERVER_HANDOFF.md`.

---

## JetBrains — décision d'API prise, migration **non faite**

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

### État : non migré

`Editors/JetBrains` (105 fichiers Kotlin/Java, 1,4 Mo) n'a **pas** été audité point par point ni
migré. Il faudra, dans l'ordre :

1. dresser son inventaire comme ci-dessus pour VS Code ;
2. brancher `LspServerSupportProvider` sur `froglet-lsp`, avec **la même résolution de serveur**
   que les deux autres greffons (voir `Editors/Neovim/lua/froglet/server.lua` et
   `Editors/VSCode/src/froglet-lsp-resolve.js`) ;
3. ne retirer l'indexation maison **qu'après** vérification de parité — et les trois points qui
   bloquent VS Code bloqueront très probablement JetBrains de la même façon.

Ce qui est acquis : **le contrat**. Le serveur parle le LSP standard sur stdio, la résolution du
serveur et la politique de version sont fixées et identiques pour les trois éditeurs, et le
présent document donne la méthode : inventorier, comparer, ne supprimer qu'après.
