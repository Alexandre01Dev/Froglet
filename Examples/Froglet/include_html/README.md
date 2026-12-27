# `include "page.html" as page;`: an HTML file in a Froglet program

The HTML file stays exactly what a browser opens. The frog written in Froglet reads it:

- `counter.html` is a **page** (it has a doctype): `include "counter.html" as page;` gives one member per `id`, a typed
  handle on the element. `page.more` is the `<button id="more">`, an `HtmlButton`.
- `badge.html` is a **fragment** (one root element, no `<html>`, `<body>` or doctype): `include "badge.html" as Badge;`
  makes `<Badge label="Ready" tone="green" />` a component in a `.fletx` screen. Its named `<slot name="label">` is the
  parameter `label`, its root's `data-tone` the parameter `tone`, both `String`s whose defaults are what the file
  writes. An unnamed `<slot>` would take the children.

There is no hole, loop or condition in the HTML: `{x}` in a fragment is the text `{x}`, shown as written. The values
come from the program (`page.line.setText(…)`, a component's arguments).

Froglet has no property setters, so a handle's value is read and written with methods: `page.line.text()` and
`page.line.setText("…")`. FLET1775 says so, with the line to write, when a program writes `page.line.text = "…"`.

| File | What it is |
|---|---|
| `counter.html`, `counter.css` | the page and its stylesheet, as a browser opens them |
| `main.flet` | the page's script: one more click, one more in the paragraph |
| `wrong.flet` | an id the page does not have (`page.mroe`) |
| `badge.html` | a fragment |
| `screen.fletx` | a screen using the fragment as a component |
| `screen_wrong.fletx` | a parameter the component does not have (`labl`) |

## The commands, run on Linux

The frog written in Froglet ran hosted on the C# frog's IL tier, as `Tools/FrogCliSelfHost/tests/Html.sh` runs it:
its sources assembled into a folder (the first block of Html.sh), and a `boot.flet` there that calls
`Cli.Commands.runCli` once per command below, each line `print("exit ${runCli(["check", "main.flet"])}");`. The
example's files were copied to `/tmp/ih/ex`, the folder the CLI took as its current folder:

```
cd <assembled sources> && FROG_CWD=/tmp/ih/ex frog run --il boot.flet
```

What each command printed (machine "agents", 2026-12-17):

```
$ frog check main.flet
OK main.flet (98 functions, 861 instructions)
exit 0
$ frog check wrong.flet
error FLET1771: The page 'counter.html' has no element with the id 'mroe' (2 id(s); nearest: more).
  --> /tmp/ih/ex/wrong.flet:5:6
  |
5 | page.mroe.onClick(fun(e: Event) {
  |      ^^^^
  = help: 'counter.html' has the id 'more': page.more.
  = write: page.more.onClick(fun(e: Event) {

error: Compilation failed: 1 error(s)
exit 1
$ frog check --format agent wrong.flet
/tmp/ih/ex/wrong.flet:5:6 FLET1771 The page 'counter.html' has no element with the id 'mroe' (2 id(s); nearest: more). 'counter.html' has the id 'more': page.more.
  write: page.more.onClick(fun(e: Event) {
error: Compilation failed: 1 error(s)
exit 1
$ frog build --target web main.flet -o out
Built web bundle: /tmp/web1/ih/ex/out/main.js (runtime: froglet-vm.js)
Built page: /tmp/web1/ih/ex/out/counter.html
exit 0
$ frog run main.flet
error FLET1776: 'main.flet' includes the page 'counter.html', whose elements exist in a browser only: build it with `frog build --target web main.flet -o out` and open out/counter.html.
exit 1
$ frog check screen.fletx
OK screen.fletx (123 functions, 3012 instructions)
exit 0
$ frog check screen_wrong.fletx
error FLET1773: The component 'Badge' ('badge.html') has no parameter 'labl' (it takes label, tone; nearest: label).
  --> /tmp/ih/ex/screen_wrong.fletx:6:24
  |
6 |     return <div><Badge labl="Ready" tone="green" /></div>;
  |                        ^^^^

error: Compilation failed: 1 error(s)
exit 1
$ frog build --target web screen.fletx -o out-screen
Built the screens for the web: /tmp/web1/ih/ex/out-screen
  screen.html, screen.js, froglet-vm.js, and screen.css when it includes a .moss file
exit 0
$ frog explain FLET1771
FLET1771: The included page has no element with this id.
`include "counter.html" as page;` gives one member per id of the page: page.more is the element with id="more" (an id such as main-title is the member mainTitle). Check the id in the HTML file; the message lists the nearest ids. Example: page.mroe.onClick(...) -> page.more.onClick(...).
exit 0
```

`out/` then holds `counter.html` (the source page, one line added before `</body>`:
`<script type="module" src="./main.js"></script>`), `counter.css` (copied), `main.js` (the bytecode, as a module)
and `froglet-vm.js` (the runtime, the same file a screen's page loads). Since 27 December 2026 `main.js` is JavaScript alone,
and `froglet-vm.js` is written with `--no-direct-js` only. A module script needs the page served over
http, not opened as a file.

The two `frog build --target web` outputs above were run again on 2026-12-17 after the change of
HANDOVER-web-runtime-one.md (one web runtime), with the native frog of that tree, in /tmp/web1/ih/ex: before it, the
program's page was `main.mjs` with its own runtime (Cli/WebRuntime.flet), and the screen's build was refused.

The browser run: headless Chromium from the Playwright cache, driven over its DevTools pipe by the `click.py` that
Html.sh writes into its work folder. It serves `out/`, opens `counter.html`, clicks `#more` twice with the mouse and
reads `#line`:

```
$ LD_LIBRARY_PATH=~/opt/chromium-libs/usr/lib/x86_64-linux-gnu python3 click.py \
    ~/.cache/ms-playwright/chromium_headless_shell-1255/chrome-headless-shell-linux64/chrome-headless-shell \
    out counter.html more 2 line
text: Clicked 2 times
```

To look at it by hand: `python3 -m http.server -d out 8000`, then open `http://127.0.0.1:8000/counter.html`.

## The same on Windows (PowerShell), not run

These were not run on Windows. With the assembled sources in `$src` and the example copied to `C:\tmp\ex`:

```powershell
Set-Location $src
$env:FROG_CWD = 'C:\tmp\ex'
frog run --il boot.flet
python -m http.server -d C:\tmp\ex\out 8000   # then open http://127.0.0.1:8000/counter.html
```

With a frog written in Froglet built natively, the commands are the ones above without the boot file:
`frog check main.flet`, `frog check --format agent wrong.flet`, `frog build --target web main.flet -o out`,
`frog check screen.fletx`, `frog check screen_wrong.fletx`, `frog explain FLET1771`.
