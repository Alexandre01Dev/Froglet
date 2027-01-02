# Homebrew tap for frog

> There is no public tap yet. To install frog, see [froglet.run](https://froglet.run/en/install).

`frog.rb.in` is the template of the formula: fill in the version, the address of the release's folder and the checksum of each
archive, and save it as `frog.rb`. A tap is a Git repository named `homebrew-<something>` that holds it as `Formula/frog.rb`.

The formula installs `frog`, its virtual machine and the runtime's sources, for macOS (Apple Silicon, Intel) and Linux (x64, arm64).
Homebrew updates frog (`brew upgrade frog`); `frog update --self` refuses a Homebrew install and says so.

## Updating a tap for a release

```sh
FROG_TAP_REMOTE=<the tap's Git address> bash installer/homebrew/update-tap.sh artifacts/release/<version>/frog.rb
```

## Limits

- The release's macOS programs are built off a Mac and are not signed; the formula signs them ad hoc on install, which
  Apple Silicon accepts for a program the user installed. Distributing to others without that step needs a Developer
  ID certificate and notarization (`codesign --options runtime`, `xcrun notarytool`).
