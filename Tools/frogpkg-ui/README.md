# frogpkg-ui: pixel comparison and layout checks of the frogpkg site

Two scripts prove that a new build of the registry's site (`Froglet.Registry`, assembly `frogpkg`) draws the same
pixels as an old one, on every page, in the light and dark themes (a third, `layout-checks.mjs`, checks where things
are drawn on one build: see [Layout checks](#layout-checks)):

- `make-fixture.mjs` builds a store from scratch with a built `frogpkg.dll` and `frog.dll`: accounts, tokens, a
  signing key, real packages of `Packages/`, a yanked version, docs.
- `compare.mjs` shoots every screen on two running servers, each serving its own copy of that store, and compares
  the shots pixel by pixel.

Requirements: .NET 10, node 22 or later, `playwright-core` and `pngjs` (installed in a scratch folder, see below),
Playwright's Chromium. Everything runs on loopback; nothing reaches another machine.

## 1. Build

Release builds of the registry and of the `frog` CLI, in each checkout to compare:

```bash
export MSBUILDDISABLENODEREUSE=1
dotnet build -c Release -m:2 Froglet.Registry/Froglet.Registry.csproj
dotnet build -c Release -m:2 Tools/FrogCli/FrogCli.csproj
dotnet build-server shutdown
```

Outputs: `Froglet.Registry/bin/Release/net10.0/frogpkg.dll` and `Tools/FrogCli/bin/Release/net10.0/frog.dll`.

## 2. The scratch folder

```bash
H=/c/lf-build/frogpkg-ui/harness          # any folder outside the repository
mkdir -p $H && cd $H && npm init -y && npm install playwright-core pngjs
```

`compare.mjs` finds the two modules next to itself, in the current folder's `node_modules`, or in the folder named by
`FROGPKG_UI_MODULES`: run it from `$H`.

## 3. Make the fixture once, with the OLD build

```bash
OLD=/c/lf-build/frogpkg-ui/froglet-base    # the old checkout, built
NEW=/c/lf-build/frogpkg-ui/froglet         # the new checkout, built
T=$NEW/tools/frogpkg-ui                    # these scripts
node $T/make-fixture.mjs \
  --frogpkg $OLD/Froglet.Registry/bin/Release/net10.0/frogpkg.dll \
  --frog $OLD/Tools/FrogCli/bin/Release/net10.0/frog.dll \
  --out $H/fixture
```

About a minute. It starts `frogpkg serve` on a free loopback port, then:

| What | Why it is there |
|---|---|
| `admin` (administrator), `frogengine` (verified), `alice` (not verified), each with its one-time password | sign-in, publisher pages, the verified badge |
| a token per publisher; a fixed Ed25519 key registered for `frogengine` (same key id in every fixture) | signed publishes, the signing-keys lists |
| `byte_buffer`, `lz4_block`, `block_storage`, `append_log`, `paged_list`, `paged_map` by `frogengine`, signed | READMEs with code blocks, dependencies and dependents, docs with several modules |
| `bounded_cache` by `alice`, unsigned | the unsigned card, a second publisher |
| `lz4_block` 0.1.1 (yanked) and 0.2.0 (adds a dependency on `byte_buffer` and a PNG under `docs/`) | the version menu, the yanked notice, "Since 0.1.1", the Code tab's non-text file |

It waits until every version's docs are built and the download counts are written, stops the server, runs
`frogpkg admin jobs`, and writes `fixture.json`: the accounts with their passwords and tokens (a throwaway local
store), the signing key id, the versions, and the `subjects` `compare.mjs` shoots. `--packages` names another
`Packages/` folder, `--force` replaces an existing fixture, `--keep-work` keeps `work/` (package copies, `FROG_HOME`)
for debugging; `make-fixture.log` has every command and its output.

The new build must serve the same store: its schema migrations run at start, on its own copy.

## 4. Copy it twice, start old and new

Never serve the fixture itself: a server writes to its store (sessions, sign-in counters). Make fresh copies for each
comparison run: sign-ins are limited to 20 an hour per account and store, and `compare.mjs` signs in once per side.

```bash
cd $H
rm -rf store-old store-new && cp -r fixture store-old && cp -r fixture store-new
dotnet $OLD/Froglet.Registry/bin/Release/net10.0/frogpkg.dll serve --db sqlite:store-old/registry.db \
  --blobs file:store-old/blobs --host 127.0.0.1 --port 18791 --no-worker &
dotnet $NEW/Froglet.Registry/bin/Release/net10.0/frogpkg.dll serve --db sqlite:store-new/registry.db \
  --blobs file:store-new/blobs --host 127.0.0.1 --port 18792 --no-worker &
```

`--no-worker` keeps the stores still while they are shot (the fixture has no pending job left). Same options on
both sides: open registration, a theme folder or a playground would change pages.

## 5. Compare

```bash
cd $H
node $T/compare.mjs --old http://127.0.0.1:18791 --new http://127.0.0.1:18792 \
  --fixture fixture/fixture.json --out shots/$(date +%Y%m%d-%H%M%S)
```

About three minutes for 31 screens and 80 pairs. For each screen, width and theme it writes
`<out>/<screen>/<width>-<theme>/old.png`, `new.png` and `diff.png` (differing pixels red over the old image faded),
then `<out>/compare.json` and a table: screen, theme, width, share of differing pixels, their count, and notes (size
mismatch, HTTP status mismatch, theme not applied, retries). Exit code 0 only when every pair is identical.

- Widths: 1280 px for every screen, 390 px as well for home, the package page, the Code tab, a yanked version, the
  first docs page, sign-in and the account page. Full-page shots, device scale factor 1.
- Themes: `light` and `dark` are the reader's stored choice (`localStorage['frogpkg-theme']` set before any script
  runs, as the toggle stores it) on a light system; `dark-media` (home, package page) has no stored choice and a
  dark `prefers-color-scheme`. Each shot checks that the page really shows the theme asked for.
- Stable shots: animations, transitions and the caret are off (a style sheet added with the CSP bypassed, reduced
  motion, Playwright's `animations: "disabled"`), the page waits for network idle and its fonts, and each side
  captures until two consecutive captures are byte-identical.
- The two shots of a pair are taken one right after the other. Relative times ("12 minutes ago") still change
  when a minute (or, after an hour, an hour) turns between them: a differing pair is shot again once (`--retries`,
  default 1), and the earlier attempt is kept as `*.attempt1.png`. A real difference differs again.
- Seen with the old build on both sides, besides those times: now and then one load of a package page draws the
  keyword pills of the metadata card a subpixel off (a few hundred to 1,500 pixels, both loads stable on their
  own); the retry absorbs it too. `--retries 0` shows the raw pairs.
- Signed-in screens (account, package settings, a package page with the Settings tab) sign in as `frogengine`
  through the sign-in form, once per side.
- `--only home,account` shoots some screens only; `--chrome` (or `CHROME`) names another Chromium.

Run from the Claude desktop app, `%LOCALAPPDATA%` is virtualized and Chromium refuses to start from the path
Playwright gives (`spawn UNKNOWN`, "side-by-side configuration is incorrect"); `compare.mjs` takes the same file
from `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Local\ms-playwright\` when it exists.

## The screens

home · search with hits and with none · `lz4_block` on each tab (Readme with "Since 0.1.1", Code with a `.flet`
file, with a nested `.flet` of `paged_list`, with a PNG, Versions, Dependencies, Dependents) · `paged_map`'s
dependencies · `block_storage`'s dependents · `lz4_block` 0.1.0 ("First version") · 0.1.1 (yanked) · `append_log`
(README with code blocks) · `bounded_cache` (unsigned) · `paged_list`'s docs: first page, API index, an API module,
examples, search · `lz4_block`'s `versions.html` · publishers `frogengine` and `alice` · sign-in · register ("By
invitation") · a missing package · an unknown route · the account page and `lz4_block`'s settings as `frogengine`
· `lz4_block` signed in as its owner.

Not shot: hover and focus states, the result pages of forms (token created, key added, owner added), runnable
examples' Run bar (needs `--playground` and a run origin), the "docs being built" page.

## Proving the harness

Run it with the OLD build on both sides (two servers, two copies): every pair must read 0.00 % with 0 pixels.

## Layout checks

A pixel comparison proves that nothing moved; it cannot say that something sits where it should, or that it
answers the keys. `layout-checks.mjs` checks that on one running build serving a copy of the fixture, in the same
Chromium:

```bash
cd $H
node $T/layout-checks.mjs --url http://127.0.0.1:18792 [--only header-search] [--chrome <chrome.exe>]
```

Each check prints `ok` or what is wrong, with the measures; the exit code is 1 when one fails, 2 on an error.

| Check | What it requires |
|---|---|
| `header-search` | at 1280 and 390 px, on the home page and on a search with a long query: the header's search text starts at least 4 px right of the magnifier and, where the `/` key is shown, ends at least 4 px left of it |
| `search-suggest` | at 1280 and 390 px, in the header's box and the home page's: typing `lz` lists `lz4_block` first (the fixture's packages), linked to its page, under the box, as wide as it, inside the page and over the rest; `aria-expanded` true; ArrowDown selects it (`aria-selected`, `aria-activedescendant`); Escape hides the list and keeps the text; Enter on it opens `/packages/lz4_block`; the page's policy refuses no request |

A check is written to fail on the build that had the bug: `header-search` fails on the site before the fix (the text
started under the magnifier and ran under the `/` key).
