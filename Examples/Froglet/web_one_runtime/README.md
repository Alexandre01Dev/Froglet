# web_one_runtime: a program with an HTML page and a screen, on one web runtime

`frog build --target web` of the frog written in Froglet (Tools/FrogCliSelfHost) writes two kinds of page:

- the page a **program** includes: `main.flet` has `include "cart.html" as page;`, and `page.add` is the
  `<button id="add">` of `cart.html`;
- the page of a **screen**: `screen.fletx` declares `export fun App(): Node`, written in markup.

Since 27 December 2026 a page's module is JavaScript alone and brings no runtime; what follows is about the other form, which
`--no-direct-js` asks for (`Docs/froglet/web.md`).

**Both pages load the same `froglet-vm.js`**, byte for byte: the module (`main.js`, `screen.js`) holds the compiled
bytecode, and `froglet-vm.js` runs it in the browser. Int and Float stay apart in it, as in the native and C# engines:
two clicks show `half: 2.5`, where the earlier runtime of programs (`Cli/WebRuntime.flet`, no longer used) showed
`half: 2` (it divided two whole Floats as Ints).

| File | What it is |
|---|---|
| `cart.html` | the page, as a browser opens it: a button and a paragraph |
| `main.flet` | its script: one click, one more item at 2.5, the total and its half in the paragraph |
| `values.flet` | the same `summary` function printed for 1, 2 and 3 items, to compare with `frog run` |
| `screen.fletx` | a screen: the same cart as `state` and `derived` values |

## The commands, run on Linux

`frog` is the native frog of this tree, made by `Tools/FrogCliSelfHost/selfcompile.sh` (here
`OUT=/tmp/web1/sc FROG=<an earlier native frog> bash Tools/FrogCliSelfHost/selfcompile.sh`, then `$OUT/frog-next`
copied to `frog`). It finds the C runtime of `frog run` through `FROG_REPO_ROOT`. Run from this folder (agents machine,
2026-12-17):

```
export FROG_REPO_ROOT=<repository root>
frog check main.flet
frog check screen.fletx
frog build --target web main.flet -o out --no-direct-js
frog build --target web screen.fletx -o out-screen --no-direct-js
cmp out/froglet-vm.js out-screen/froglet-vm.js && echo "same froglet-vm.js"
frog run values.flet
frog run main.flet
```

What they printed:

```
$ frog check main.flet
OK main.flet (232 functions, 4090 instructions)
$ frog check screen.fletx
OK screen.fletx (127 functions, 3103 instructions)
$ frog build --target web main.flet -o out
Built web bundle: <this folder>/out/main.js (runtime: froglet-vm.js)
Built page: <this folder>/out/cart.html
$ frog build --target web screen.fletx -o out-screen
Built the screens for the web: <this folder>/out-screen
  screen.html, screen.js, froglet-vm.js, and screen.css when it includes a .moss file
$ cmp out/froglet-vm.js out-screen/froglet-vm.js && echo "same froglet-vm.js"
same froglet-vm.js
$ frog run values.flet
1 x 2.5 = 2.5 (half: 1.25, pairs: 0)
2 x 2.5 = 5 (half: 2.5, pairs: 1)
3 x 2.5 = 7.5 (half: 3.75, pairs: 1)
$ frog run main.flet
error FLET1776: 'main.flet' includes the page 'cart.html', whose elements exist in a browser only: build it with `frog build --target web main.flet -o out` and open out/cart.html.
```

The C# frog (`Tools/FrogCli`) prints the same three lines for `frog run values.flet`.

What each build writes:

| Folder | Files (bytes) |
|---|---|
| `out/` | `cart.html` (214: the page with `<script type="module" src="./main.js"></script>` added before `</body>`), `main.js` (44,086: the module), `froglet-vm.js` (49,074) |
| `out-screen/` | `screen.html` (566: the templates the markup clones), `screen.js` (28,645), `froglet-vm.js` (49,074) |

## In a browser

A page that loads a JavaScript module is opened from a web server, not from `file://` (these two lines were not run
here; the checks below used the same kind of server, Python's, started by click.py):

```
python3 -m http.server --directory out 8000          # then open http://127.0.0.1:8000/cart.html
python3 -m http.server --directory out-screen 8001   # then open http://127.0.0.1:8001/screen.html
```

Two clicks on "Add one" in each page, in headless Chromium (`click.py` of `Tools/FrogCliSelfHost/tests/Html.sh`):

```
cart.html:   2 x 2.5 = 5 (half: 2.5, pairs: 1)
screen.html: 2 x 2.5 = 5 (half: 2.5)
```

The same page built by the frog before this change (its `main.mjs` with the runtime of `Cli/WebRuntime.flet`) showed
`2 x 2.5 = 5 (half: 2, pairs: 1)`.

## The same in PowerShell (not run: nothing was built on Windows)

```
$env:FROG_REPO_ROOT = (Resolve-Path ../../..).Path
frog check main.flet
frog check screen.fletx
frog build --target web main.flet -o out
frog build --target web screen.fletx -o out-screen
if ((Get-FileHash out/froglet-vm.js).Hash -eq (Get-FileHash out-screen/froglet-vm.js).Hash) { "same froglet-vm.js" }
frog run values.flet
py -m http.server --directory out 8000
```
