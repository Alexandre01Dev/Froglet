# Documentation Froglet

Le site propose deux points d’entrée en français :

- [`index.html`](index.html) — **index de référence généré** : mots-clés, opérateurs, signatures d’API, membres, événements, extraits et diagnostics présents dans les métadonnées sélectionnées.
- [`guide/index.html`](guide/index.html) — **guide explicatif écrit à la main** : fonctionnement du langage, exemples, intégration hôte et état honnête des fonctionnalités.

Le guide utilise seulement HTML sémantique, CSS local et un petit script JavaScript local. Il s’ouvre depuis `file://`, fonctionne hors ligne et ne charge ni CDN, ni police, ni kit d’interface. Pour publier les deux pages, copier tout le dossier `Docs/`, pas seulement ses fichiers HTML : les styles et le script du guide sont dans `guide/`.

## Référence générée

Ne pas modifier `Docs/index.html` directement. Il est produit par :

```bash
node Editors/Language/generate.mjs
```

La référence consomme `Editors/Language/froglet-language.json` et les fichiers `.fleti` sélectionnés. Ces métadonnées servent d’index aux outils ; elles ne sont ni l’inventaire complet du compilateur, ni une preuve que chaque contrat respecte toutes les sémantiques d’exécution ou chaque backend. À l’instantané décrit ici, les compteurs affichent 25 types et 138 diagnostics répertoriés, mais ils omettent notamment les types d’unités et les diagnostics `FLET27xx` et `FLET1801`.

La commande de vérification :

```bash
node Editors/Language/generate.mjs --check
```

compare les artefacts générés avec les entrées de métadonnées et d’interfaces. Elle détecte une dérive de génération ; **elle ne teste pas le compilateur Froglet et ne certifie pas l’exhaustivité ou la conformité sémantique**. `npm test` dans `Editors/VSCode` lance cette même vérification de génération.

## Guide explicatif

Le guide est maintenu manuellement dans `Docs/guide/index.html`, `styles.css` et `guide.js`. Il faut y distinguer l’implémentation intégrée des propositions de conception :

1. `FROGLET_DELIVERED_FEATURES.md`, avec les tests et le code correspondants, est la référence positive du comportement livré.
2. `FROGLET_SPEC.md` décrit aussi des cibles et peut inclure des éléments futurs.
3. Le roadmap contient des sections historiques ou contradictoires ; ne pas l’utiliser seul comme état des fonctionnalités.

À cet instantané de développement, l’inventaire rapporte 693 tests Froglet réussis au point d’audit A4/A5/A6. Ce nombre n’annonce pas une version 0.2 stable. Les fermetures A2, `async/await`, `Result`/`match`, les backends Froglet JS/WASM, le chargement `.fbc` et l’AOT persistant ne doivent pas être présentés comme disponibles tant qu’ils ne sont pas intégrés et vérifiés sur la branche courante.

Le guide renvoie à la [référence générée](index.html), à l’[inventaire livré](../FROGLET_DELIVERED_FEATURES.md), à la [spécification](../FROGLET_SPEC.md) et au [roadmap](../FROGLET_IMPLEMENTATION_ROADMAP.md). Les liens du dépôt fonctionnent depuis l’arborescence locale et les vues du dépôt ; une publication qui ne contient que `Docs/` ne peut pas fournir les fichiers Markdown situés à la racine.
