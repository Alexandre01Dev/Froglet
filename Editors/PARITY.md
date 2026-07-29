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

## JetBrains — non audité

`Editors/JetBrains` n'a **pas** été audité, et son greffon n'a **pas** été migré. Le travail
reste entier, et la question d'API (LSP4IJ contre l'API LSP propriétaire, réservée aux IDE
payants) reste à trancher.

Ce qui est déjà acquis pour ce chantier-là : **le contrat**. Le serveur parle du LSP standard
sur stdio, la résolution du serveur et la politique de version sont fixées et identiques pour
les trois éditeurs (voir `Editors/Neovim/lua/froglet/server.lua`, qui est la référence
d'implémentation), et le présent document donne la méthode : inventorier, comparer, ne
supprimer qu'après.
