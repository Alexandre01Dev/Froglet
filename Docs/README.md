# Docs

`index.html` est la **référence générée** du langage Froglet. Un seul fichier, sans dépendance
externe : il s'ouvre depuis le disque, en `file://`, ou depuis n'importe quel hébergement
statique, et il fonctionne hors ligne.

## Ne pas le modifier à la main

Il est produit par le générateur qui alimente déjà les greffons d'éditeur :

```bash
node Editors/Language/generate.mjs
```

Ses sources sont `Editors/Language/froglet-language.json` et les fichiers d'interface `.fleti`
du moteur — **les mêmes que lisent les greffons et le serveur de langage**. C'est ce qui garantit
que la page ne peut pas dériver en silence :

```bash
node Editors/Language/generate.mjs --check
```

échoue si le langage a bougé et pas la page. `npm test` dans `Editors/VSCode` lance déjà cette
vérification.

## Ce qu'il contient, et ce qu'il ne contient pas

**Généré** : mots-clés, opérateurs, types, API native par module, membres de types, événements,
extraits, et les 138 codes de diagnostic.

**Non généré, et volontairement** : les explications. Pourquoi le typage est graduel, pourquoi on
construit avec `ClassName(arguments)` plutôt qu'avec `new`, comment s'organisent les modules — ça
s'écrit à la main et ça ne se déduit pas d'une table de symboles. Ces textes restent dans
`FROGLET_SPEC.md`, `FROGLET_DELIVERED_FEATURES.md` et `FROGLET_PLUGIN_HANDOFF.md`, où ils sont
relus. La page y renvoie.

## Publier

Le fichier est autonome : le déposer tel quel suffit (GitHub Pages, un bucket, un dossier
`public/`). Aucun script de construction, aucune dépendance à installer.
