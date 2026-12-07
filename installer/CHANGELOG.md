# frog releases

## 0.1.1

- `frog new --ui` creates a project with a window: `ui/app.fletx` and its style `ui/app.moss`; `frog new --gui` asks the project's
  questions in FrogLight's project window (installed by `frog setup`). The 0.1.0 `frog` had neither.
- MOSS: this release's `frog` carries its MOSS provider (the LilyFrame style compiler), so a project that includes a `.moss` file
  builds; 0.1.0 answered `FLET1280` to it. `build-release.sh` now refuses to build a `frog` without the provider.
- `frog` is built from `main` as of 92132063 (plus the build-release.sh guard); FrogLight and its engine are the ones of 0.1.0.

## 0.1.0

First release.
