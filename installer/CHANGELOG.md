# frog releases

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
