# frog releases

## 0.1.1

- `frog new --ui` (and `--gui`) create a project with a window: `ui/app.fletx` and its style `ui/app.moss`. The 0.1.0 `frog` did not
  have them.
- MOSS: this release's `frog` carries its MOSS provider (the LilyFrame style compiler), so a project that includes a `.moss` file
  builds; 0.1.0 answered `FLET1280` to it. `build-release.sh` now refuses to build a `frog` without the provider.
- `frog` is built from `main` as of 92132063 (plus the build-release.sh guard); FrogLight and its engine are the ones of 0.1.0.

## 0.1.0

First release.
