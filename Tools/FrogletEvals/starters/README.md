# Starters: small Froglet projects to copy

Each folder here is a runnable project cut from one of the repository's working programs, reduced to its smallest
complete form. To start a project of that kind, copy the folder and change it; do not start from an empty file.

## Format

`starters/<area>/<name>/` holds:

- the project as `frog` expects it: `project.pad` and the sources (files copied as they are, nothing generated);
- `README.md`, ten lines at most: what it shows, the one command that runs it on a line `Run: <command>` (where
  `frog` stands for the frog command; the command runs in bash, in the starter's folder), what to change first;
- `expected.txt`: the exact standard output of that command, as the reference `frog` printed it;
- `SOURCE.md`: one line, the path of the working program it was cut from.

## Areas

| Area | Starters |
|---|---|
| `several-files` | `modules` (several modules, a manifest), `local-package` (a path dependency), `tests` (`frog test`) |
| `files-json-network` | `read-write-file`, `json-typed` (JSON to and from records), `http-local` (a server and a client on loopback) |
| `plugins` | Bytecode only on preview builds without `std.plugins` (FLET1725). `host-and-plugin` (a plugin typed by a shared interface), `fuel-and-caps` (a budget and granted capabilities), `store-reload` (state kept across a reload) |
| `native-code` | `extern-zlib` (a C library through `extern`), `env-permission` (a capability the manifest grants). No starter builds with the native backend: see below |
| `interface` | `counter` (a state, a click, MOSS styles), `todo-form` (a list fed by a form), `themed-forms` (light and dark, a phone and a desktop form), `lilyframe` (a LilyFrame site: `site = "ui"`, so a bare `frog build` builds it; `frog new <name> --template lilyframe` and `npm create lilyframe` start from it). They need a `frog` with MOSS: release 0.1.2 builds them; a development build without LilyFrame gives FLET1280 |

An area with no working program to cut from has no starter: it is reported, not invented.

One is reported on 2026-12-17. A starter for the native backend waits for `Froglet/Native/froglet-rt.c` to build on Linux: it calls
`strdup` and uses `PATH_MAX` without the declarations they need, so `frog run --native` fails there with gcc and
with clang.

## Check

```bash
bash Tools/FrogletEvals/scripts/check_starters.sh [--frog "<command>"] [<area>/<name>...]
```

It copies each starter (all by default) to a temporary folder, runs its `Run:` command, compares the standard
output with `expected.txt`, prints `ok <area>/<name>` or `FAIL <area>/<name>: <first differing line>`, and exits
with the number of failures. Example: `--frog "dotnet ~/worktrees/froglet-evals/Tools/FrogCli/bin/Debug/net10.0/frog.dll"`.
