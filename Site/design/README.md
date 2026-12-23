# The look of froglet.run

The drawings that the site was made from. The site itself is in `content/`, `shell/` and `home/`; `page-compiler/` and `ribbit-overlay/` still make what it loads. Each folder opens in a browser once served over HTTP, for example with `python3 -m http.server` from here.

| Folder | What it is |
|---|---|
| `accueil/` | the home page being worked on. Each section has its own frog: it pushes the wheel that the program draws, dances, balances on a wheel, throws a die, hunts old words |
| `doc/` | a page of the documentation, with the code of `accueil/`: the course on the left, examples one can change, an exercise that checks itself |
| `accueil-3-blanc/` | the version before it |
| `accueil-2-etang/` | the same page with a pond all around; set aside, kept for its drawings |
| `accueil-1-blanc/` | the white page before it |
| `page-compiler/` | what makes `froglet/`: the compiler and the real `frog`, built for a page (`build.sh`, `NOTES.md`) |
| `ribbit-overlay/` | what makes `ribbit/`: Ribbit in a window over a page, with its editor, its problems and its terminal (`build.sh`) |
| `identite/` | the logo, the mascot and its poses, a page to adjust them (`editeur.html`), and the code that draws them (`source/`) |

`accueil/` runs the real compiler and the real `frog`, both written in Froglet, in the page, and opens the real Ribbit over it. The built files are not in this repository: put the output of `page-compiler/build.sh` in `froglet/` and the one of `ribbit-overlay/build.sh` in `ribbit/`, beside `accueil/`. Without them the page still opens; what the reader types is then only read for a few known cases.

Fonts: Nunito and JetBrains Mono, both under the SIL Open Font License.
