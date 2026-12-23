# Home page, version 5: where it stands (2026-12-23, 00:50)

Each section has its own frog, drawn by `pantin.js` (joints, eased poses) except the first one (`marche.js`).

| Section | Scene | Behind the code |
|---|---|---|
| The wheel | `marche.js`, `forme.js`, `ligne.js` | the real compiler draws the shape; any shape rolls; too low for its hands, the frog gives up |
| Dance | `danse.js`, `tadpole.js`, `menu.js` | enums chosen in the nodes or in the code; a program the nodes cannot draw is compiled and played |
| Other languages | `cirque.js`, `lien.js`, `interop.js` | both directions; `../fais-interop.py` writes the data again when the Interop session adds languages in `.work/accueil5/interop` |
| Own syntax | `coffre.js`, `langues-du-de.js` | real: grammar, file and program are compiled in the page |
| AI | `robot.js`, `terminal.js` | the real `frog` (`froglet/frog-cli.js`), over a folder held in memory, with `ls`, `cd`, `cat`, `pwd` around it. Ribbit's terminal has the same one |
| Old habits | `filet.js`, `reflexes.js` | recorded from frog; edited text is repaired by the compiler of the page (`repare` in `vrai.js`) |
| Outputs | `magie.js`, `sorties.js` | commands and results recorded on this Mac (`.work/accueil5/sorties/captures`); the web page is compiled and runs where it is shown |
| Library | `rayon.js`, `sorties.js` (`LIVRES`), `livre-frog.js`, `bassin.js` | nineteen books; each example can be edited and runs in the page. `fs`, `cli`, `test`, `contracts` and `dew` go through the real `frog`; the shader of `dew` is drawn by the graphics card |
| The course | `etapes.js` | |

"Ouvrir dans Ribbit" opens the real workbench: `ribbit/` is a link to `.work/ribbit-overlay`, `froglet/` a link to `.work/page-compiler/dist`.
`../version.sh accueil5 N` changes the version of every file. `essai-*.html` are contact sheets of the scenes.
