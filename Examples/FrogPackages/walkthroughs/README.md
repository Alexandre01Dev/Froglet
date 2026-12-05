# Package walkthroughs

One walkthrough per package feature, each a page of real `frog` commands with what they print:

| Walkthrough | What it shows |
|---|---|
| [publish.md](publish.md) | `frog publish --dry-run`, signing keys, publishing, why a published version never changes, `frog search` |
| [add.md](add.md) | `frog add` (and the one-day wait for new versions), `frog run`, `frog list`, `frog remove` |
| [lock.md](lock.md) | `frog.lock`, `frog install --frozen`, a new version that does not move the lock, `frog update` |
| [yank.md](yank.md) | `frog yank`: locked projects keep installing the version, new dependencies do not pick it; `--undo` |

They use the projects next to them: `../libraries/text`, `../libraries/json` and `../weather` (see
[../README.md](../README.md)), `report` (an application that imports `json` before it depends on it) and `text-0.1.1`
(`text` one patch later). Every walkthrough starts from an empty registry and a fresh copy of these folders.

## Running one yourself

```bash
Examples/FrogPackages/walkthroughs/walkthrough.sh add
```

The script builds `frog` and frogpkg, starts frogpkg on 127.0.0.1 with an account and a token (as
`../run-frogpkg.sh` does), copies the projects into a temporary folder and runs the `$` lines of the walkthrough's
`console` blocks one by one, printing what each prints. `KEEP=1` leaves the server and the folder in place afterwards.
Nothing leaves the machine.

## How they are checked

`Tests/Froglet.Registry.Tests/PackageWalkthroughTests.cs` runs every walkthrough as written, with the real `frog`
against a frogpkg started by the test. Under each `$` line, the lines written are the ones the command must print, in
that order (frog prints a few more: progress, sizes, timings, hashes). A command ends with exit code 0 unless the line
says `# exits 1`. The walkthroughs use only `frog`, `cd`, `cat` and `rm -r`, which the test knows; a new walkthrough is
added to the table above and to `PackageWalkthroughTests.Names`.
