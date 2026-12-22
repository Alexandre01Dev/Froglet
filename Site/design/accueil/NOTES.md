# Home page, version 5: where it stands (2026-12-23, 00:10)

Each section has its own frog, drawn by `pantin.js` (joints, eased poses) except the first one (`marche.js`).

| Section | Scene | Behind the code |
|---|---|---|
| The wheel | `marche.js`, `forme.js`, `ligne.js` | the real compiler draws the shape; any shape rolls; too low for its hands, the frog gives up |
| Dance | `danse.js`, `tadpole.js`, `menu.js` | enums chosen in the nodes or in the code; a program the nodes cannot draw is compiled and played |
| Other languages | `cirque.js`, `lien.js` | same function in five files, `.work/accueil5/langages`; the messages are to be replaced by the ones the agent copied |
| Own syntax | `coffre.js`, `langues-du-de.js` | real: grammar, file and program are compiled in the page |
| AI | `robot.js`, `terminal.js` | waits for `froglet/frog-cli.js` |
| Old habits | `filet.js`, `reflexes.js` | recorded from frog; edited text is repaired by the compiler of the page (`repare` in `vrai.js`) |
| Outputs | `magie.js`, `sorties.js` | provisional texts, to replace from `.work/accueil5/sorties` |
| Library | `rayon.js`, `sorties.js` (`LIVRES`) | one book only for now, same source |
| The course | `etapes.js` | |

"Ouvrir dans Ribbit" opens the real workbench: `ribbit/` is a link to `.work/ribbit-overlay`, `froglet/` a link to `.work/page-compiler/dist`.
`../version.sh accueil5 N` changes the version of every file. `essai-*.html` are contact sheets of the scenes.
