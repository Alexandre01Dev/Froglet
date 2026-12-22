# The look of froglet.run

Drawings, not the site yet. Each folder opens in a browser once served over HTTP, for example with `python3 -m http.server` from here.

| Folder | What it is |
|---|---|
| `accueil/` | the home page being worked on. Each section has its own frog: it pushes the wheel that the program draws, dances, balances on a wheel, throws a die, hunts old words |
| `doc/` | a page of the documentation, with the code of `accueil/`: the course on the left, examples one can change, an exercise that checks itself |
| `accueil-3-blanc/` | the version before it |
| `accueil-2-etang/` | the same page with a pond all around; set aside, kept for its drawings |
| `accueil-1-blanc/` | the white page before it |
| `identite/` | the logo, the mascot and its poses, a page to adjust them (`editeur.html`), and the code that draws them (`source/`) |

`accueil/` runs the real compiler, written in Froglet, in the page, and opens the real Ribbit over it. Both are built elsewhere and are not in this folder: it expects them beside it, in `froglet/` and `ribbit/`. Without them the page still opens; what the reader types is then only read for a few known cases.

Fonts: Nunito and JetBrains Mono, both under the SIL Open Font License.
