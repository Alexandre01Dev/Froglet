# Ribbit dans une page

Tout ce qu'il faut pour qu'un lecteur change le code d'une page et voie, à droite, ce que ce code dessine. Des fichiers
statiques : aucun serveur à écrire, rien à installer. À essayer : `try.html` (et `try.html?lang=en`), par un serveur de fichiers.

`READY` porte la version. Le fichier disparaît pendant une mise à jour et revient en dernier : ne copiez rien sans lui.

## Le petit éditeur, dans la page

```html
<div id="notes">
  <pre data-file="main.fletx"><code>…</code></pre>      <!-- le code reste lisible sans JavaScript -->
  <pre data-file="notes.moss"><code>…</code></pre>
</div>
<script type="module">
import { mount } from "/kit/kit.js";
mount(document.querySelector("#notes"), { froglet: "/kit/froglet/", project: "notes" });
</script>
```

Le code écrit par la page (et coloré par elle, si elle le veut) reste ce que l'on lit. L'éditeur de Ribbit prend sa place quand
le lecteur clique dedans ou appuie sur Entrée ; Échap rend le clavier à la page. À côté, ou dessous sur un téléphone, on voit ce
que le code dessine. Les boutons « Recommencer » et « Ouvrir dans Ribbit » sont dans la barre. Sans `<pre>`, donnez
`files: { "index.html": "…", "style.css": "…" }`.

| Option | |
| --- | --- |
| `files`, `active` | les textes par nom de fichier (à la place des `<pre>`), et celui qui est devant |
| `view` | `true` : à côté du code ; `false` : rien ; un élément de la page : dessiné dedans (il lui faut une taille et `position: relative`) |
| `theme` | `"light"` ou `"dark"` ; sans lui, le `color-scheme` de l'élément. `block.setTheme("dark")` ensuite |
| `colors` | par-dessus celles du thème, par les noms de Ribbit : `{ "editor.background": "#fff", "tok.keyword": "#0a5" }` |
| `locale` | `"fr"` ou `"en"` ; sans lui, la langue de la page |
| `lines` | `[6, 24]` : le moins et le plus de lignes visibles |
| `large` | `false` retire le bouton « Ouvrir dans Ribbit » |
| `project`, `frog` | pour le grand Ribbit : le nom du projet, le terminal |
| `froglet`, `page`, `others`, `ahead`, `css` | ceux de `maker`, plus bas |
| `onChange(files)` | à chaque changement |

`mount` rend `{ files, open(), reset(), put(nom, texte), show(nom), setTheme(theme), close() }`.

Le cadre du bloc prend ses couleurs dans ces variables, que la page peut changer sur `ribbit-code` : `--ribbit-ground`,
`--ribbit-bar`, `--ribbit-ink`, `--ribbit-quiet`, `--ribbit-line`, `--ribbit-lit`, `--ribbit-focus`, `--ribbit-wrong`,
`--ribbit-radius`.

Ce qui se charge : rien de Ribbit avant que la souris ne s'arrête sur le code (135 Ko compressés) ; le compilateur de Froglet
quand un bloc avec une vue approche de l'écran, et seulement si le dossier a un fichier `.flet` ou `.fletx`.

## Ouvrir dans Ribbit, en grand, avec la vue

```js
import { ouvre, precharge } from "/kit/ribbit-ide.js";
import { maker } from "/kit/maker.js";

const files = { "main.fletx": "…", "style.moss": "…" };
button.addEventListener("pointerenter", precharge);      // facultatif : Ribbit se charge pendant que la souris arrive
button.addEventListener("click", () => ouvre({
  files,                                                 // tous les fichiers du dossier, par leur nom
  actif: "main.fletx",                                   // celui qui est devant
  depuis: element,                                       // la fenêtre sort de cet élément, et y retourne
  projet: "notes", langue: "fr", theme: "light",         // langue : "fr" ou "en" ; theme : "light" ou "dark"
  ...maker({ froglet: "/kit/froglet/", locale: "fr" }),  // donne compile et runner : les fautes, et la vue
  onFerme(files) { /* les fichiers comme le lecteur les laisse */ },
}));
```

La vue est allumée d'office ; `vue: false` la laisse éteinte au départ. Le lecteur l'allume et l'éteint dans le menu Extensions
(ou Cmd+K puis V), et son choix est gardé pour la fois suivante. Sans `runner`, Ribbit s'ouvre comme avant, sans la vue.

Pour le terminal et le bouton Lancer, ajoutez `frog: () => import("/kit/froglet/frog-cli.js")` (5 Mo, chargés à la première
commande seulement).

## Ce que la vue sait dessiner

| Fichiers | Ce qui est dessiné |
| --- | --- |
| `index.html`, `.css`, `.js` | la page, avec ses modules (`import "./autre.js"`), ses feuilles, `fetch()` et `Worker` sur les fichiers du dossier |
| `.fletx`, `.flet`, `.moss` | ce que fait `frog build --target web` ; la page est `index.html` si elle a une balise `application/froglet`, sinon elle est faite toute seule |
| un `.flet` sans écran | ce qu'il écrit |
| une `.css` changée seule | elle est échangée sans relancer la page |

Pendant que le code a une faute, la dernière page juste reste à l'écran et la faute est nommée avec sa ligne. Ce qui est écrit
dans les champs revient dans la page suivante. Une boucle sans fin est arrêtée après une seconde.

`maker` accepte aussi :

- `page: "autre.html"` : la page à montrer, quand le dossier en a plusieurs ;
- `others: { "lily.png": "data:image/png;base64,…" }` : les images et les polices, par leur nom ;
- `ahead: "…"` : un script qui passe avant ceux de la page (ce que LilyFrame a et qu'un navigateur n'a pas) ;
- `css: (text, name) => text` : une dernière main sur une feuille de style.

La page tourne dans un cadre isolé (`sandbox`) : elle n'atteint rien du site. Ce cadre hérite de la `Content-Security-Policy` du
site : si le site en a une, elle doit permettre `'unsafe-inline'` et `data:` pour les scripts et les styles, et `data:` pour les
images et les polices.

## Une page qui a déjà son petit éditeur

Il suffit d'ajouter deux fonctions à son appel de `ouvre` : `...maker({ froglet, locale, page, others, ahead })` à la place de
`compile`. Pour la documentation de LilyFrame, dans `large()` de `shell/parts/ribbit.js` :

```js
const { maker } = await import(`${from}maker.js`);
const made = maker({ froglet, locale: document.documentElement.lang, page, ahead: STAND_IN,
  others: Object.fromEntries(others.map(({ name, data }) => [name, `data:${kindOf(name)};base64,${data}`])) });
await ouvre({ files: …, actif: active, depuis: out, projet: project, langue: …, ...made, onFerme: close });
```

`dist/small/` est l'éditeur seul. Il se pilote comme celui de la documentation : `window.ribbit.open({ files, active, theme,
colors, settings, locale, change, leave })`, puis `tell("show" | "put" | "problems" | "theme" | "at" | "focus", …)`.

## Le refaire

Les sources sont dans le dépôt de Froglet, branche `claude/ribbit-view`, dossier `Site/design/ribbit-overlay` ; `kit.sh` remplit
ce dossier-ci. Ribbit vient de sa branche `claude/rendu`. Ne changez rien ici à la main : la prochaine mise à jour l'écrase.
