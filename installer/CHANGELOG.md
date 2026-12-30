# frog releases

## Next release

- **The class names of a `.moss` file.** A class is named by what it declares (`lf-6ee4d30a7f80`), so two files of one page may
  each have a style `card`. Releases 0.1.1 and 0.1.2 already did so; a frog built from the repository wrote `.moss-card`. **A
  script, a style sheet or a test that names `.moss-card` stops working, and the build does not say so.** Name the part
  yourself: `<section class={s.card} data-part="card">`, found by `[data-part=card]`.
- **The frames of an animation** end with a hash of them: `@keyframes rise` is `lf-kf-rise-d83fc2` in the page, `lf-kf-rise` in
  0.1.2. Two files may each have a `rise`. A script that compares `animationName` must look at the element instead.
  Both: Docs/froglet/fletx.md, "The class names", and Examples/Froglet/moss-names.
- **Live tokens.** `frog build --moss-tokens live` writes `background:var(--lf-accent)` where it wrote the token's value, so
  `document.documentElement.style.setProperty("--lf-accent", "#2f9e44")` restyles a running page; the build says what cannot
  follow (FLET1354). Without the option nothing changes. Docs/froglet/fletx.md, "Live tokens".
- **The `public` folder** is copied without its hidden files (`.env`, `.git`, `.DS_Store`, and also `.htaccess`; `.well-known`
  is kept) nor what a link takes from outside it. The build names each one it leaves out. On Windows links
  are not looked for: check that none of yours leads out of the folder.

## 0.1.2

- **Project window.** `frog new --gui`, `frog config --gui` and `frog install --gui` open FrogLight's project window (installed by
  `frog setup`): the project's questions, its settings, and the browsing of extensions and libraries. `frog new --ui` (0.1.1) still
  creates a project with a window in the terminal.
- **Extensions and libraries.** `frog extension …` manages the extensions, `frog install <id>` installs one (or a library), and
  `frog search` looks in the registry. Security: the project window reaches frog only through the `std.project` grant, an
  allow-list of verbs, and an update is applied only by the integrity the window was shown.
- **`frog setup` installs pond** (the project graph tool) with its page and its engine, beside FrogLight, the project window and the
  language server; `frog doctor` reports it.
- **Language.** `for (item in x?)` and `for (k, v in m?)` iterate an optional source: nothing runs when it is `null`
  (diagnostic `FLET1474` for what cannot be iterated).
- **FrogLight** keeps the operating system's window frame by default (an app asks for its own title bar in its manifest). It is
  built from the current LilyFrame with the engine the project window needs (the 0.1.0 and 0.1.1 engine showed two title bars).
- **VS Code (0.9.5) and JetBrains**: the graph view follows the function under the cursor (its callers and callees).
- `frog update --self` reports what failed instead of a blank "File access error".

## 0.1.1

- `frog new --ui` creates a project with a window: `ui/app.fletx` and its style `ui/app.moss`; `frog new --gui` asks the project's
  questions in FrogLight's project window (installed by `frog setup`). The 0.1.0 `frog` had neither.
- MOSS: this release's `frog` carries its MOSS provider (the LilyFrame style compiler), so a project that includes a `.moss` file
  builds; 0.1.0 answered `FLET1280` to it. `build-release.sh` now refuses to build a `frog` without the provider.
- `frog` is built from `main` as of 92132063 (plus the build-release.sh guard); FrogLight and its engine are the ones of 0.1.0.

## 0.1.0

First release.
