# Ribbit dans une page

Tout ce qu'il faut pour qu'un lecteur change le code d'une page et voie, à droite, ce que ce code dessine. Des fichiers
statiques : aucun serveur à écrire, rien à installer. À essayer : `try.html` (et `try.html?lang=en`), par un serveur de fichiers.

`READY` porte la version. Le fichier disparaît pendant une mise à jour et revient en dernier : ne copiez rien sans lui.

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

La page tourne dans un cadre isolé (`sandbox`) : elle n'atteint rien du site. Une `Content-Security-Policy` doit laisser
passer `frame-src 'self' data: about:`, et dans ce cadre les scripts et les styles `data:`.
