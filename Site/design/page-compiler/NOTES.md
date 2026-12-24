# Froglet in a page, with no server

Everything here is the real thing: the compiler and the `frog` command line are the Froglet programs of `Tools/`, built for the web and translated to JavaScript. Nothing is imitated and nothing goes over the network once the files are loaded.

| File of `dist/` | Size (gzip) | What it does |
|---|---|---|
| `froglet-page.js` | 4 KB | `charge()`, `compile(files)`, `run(program, element)`: the examples a reader can edit |
| `froglet-compiler.js`, `compiler.js` | 0.6 MB | the compiler, in a Worker. A small program compiles in about 60 ms |
| `froglet-run.js` | 25 KB | the machine that runs a program; it stops one that never ends |
| `frog-cli.js` | 2 KB | `charge()`, `frog(args, …)`, `send(line)`, `stop()`, `files()`: the command line |
| `frog-worker.js`, `frog-disk.js`, `frog.js` | 1.3 MB | the command line itself, over a disk held in memory |
| `frog-home.json` | 0.2 MB | what an installer puts in `~/.frog/ai`; fetched at the first `new`, `explain`, `doc`, `example`, `brief`, `init` or `ai` |

`build.sh` makes all of it from a commit. `cli/overlay.mjs` holds the few places where the command line had to learn it is in a page: `run` and `test` use the page's machine instead of a C compiler; `build --native`, `build --lib`, `mcp`, `lsp`, `debug` and `check --watch` answer with one sentence that says why they need a real machine.

Tried on 23 December, commit 4caf84ab, in Chrome: `new`, `check` (with repairs), `run`, `test`, `explain`, `doc`, `build --target web`, `fix`, and a project made by `frog new` then checked and run in its own folder. The first command takes about half a second, the next ones 20 to 200 ms.

It is JavaScript rather than WebAssembly: the values of the page runtime are the browser's own, so strings, lists and the DOM cross no border, and the file loads and starts in a quarter of a second. A WebAssembly build of the C code that `frog` writes is possible later and would mostly help programs that calculate a lot.

The home page also runs `frog dew` with it: the shader that a reader edits becomes the text the graphics card takes, in about 30 ms (`accueil/bassin.js` draws it).

`build.sh` was run from start to end on 23 December: the same files as the ones in use, but for the build stamp, which it leaves empty.

Known gaps: `frog run` on a screen (`.fletx` with an `App`) ends with code 0 and shows nothing, as the native one does.
