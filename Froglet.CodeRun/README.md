# Froglet.CodeRun

The runner behind every Froglet example a reader can run: the code blocks of a docs site, the runnable examples of
frogpkg's package pages, the playground, `frog publish`'s example checks and `frog examples check` in CI. One runner,
so an example that passes in CI behaves the same in the page.

It runs code readers wrote and code from other origins: class A (CONSIGNES §5). Its guards are listed, with a mutant
each, in `Tests/Froglet.CodeRun.Tests/mutants.py`.

## What a run is

`CodeRunner` keeps a workspace folder of its own: a `project.pad` that includes `std` and `io` (for `readLine()`),
the verified packages an example may import (FrogRunnableWorkspace: each archive checked against its published
integrity, pure Froglet only), and the example's files. Each run:

- validates the request before writing anything (`CodeRunValidation`);
- writes the files (`main.flet`, the entry, and up to 15 more), after removing the previous example's;
- builds a host of its own: the standard library writing into a capped buffer, `readLine()` reading the request's
  input, a virtual clock (the same times on every run), and no module that reaches files, the network, processes,
  the environment, native code or a window;
- compiles, then runs on the VM under an instruction budget (or on another tier: `Run(request, executor)`).

Same input, same output, on every platform: line ends are `\n` everywhere.

## Limits

| | Default | At most |
|---|---|---|
| files | | 16, named `[a-z_][a-z0-9_]{0,63}.flet`, no Windows device names |
| one file | | 64 K characters |
| all files | | 256 K characters |
| standard input | | 64 K characters |
| instructions | 10 million | 100 million |
| output kept | 64 K characters | 1 M characters |
| capabilities declared | | 16 |

There is no memory budget in the VM yet; the instruction budget bounds what a run can allocate, and a page runs the
VM in a worker it can terminate.

## Capabilities

An example declares what it needs: `net`, `fs`, `process`, `env`, `ffi`, a device capability, or `ui` (a window or a
page). This version gives none of them. An example that declares one is not run (exit 69, FLETPG08): a page shows
its expected output and the reason; `frog examples check` compiles it against frog's own host. Virtual files and
environment, a virtual HTTP endpoint and live `ui` previews are planned.

## Result

| Exit | Meaning |
|---|---|
| 0 | ran to the end |
| 1 | does not compile |
| 2 | runtime error, the instruction budget included (FLET5001) |
| 65 | the example is not valid (FLETPG07) |
| 69 | not run: a declared capability (FLETPG08), or a tier that cannot take the program (FLETPG09) |
| 70 | the runner failed (FLETPG02) |

Diagnostics carry a code, a message, a severity, a phase (`compile`, `runtime`, `host`), the example's own file name
(`util.flet`, or a package's `.frog/packages/json/json.flet`), line and column, end, offset and length, help and
notes. FLETPG04 is a warning: the output was cut at the cap.

`CodeRunJson` reads a request (`{ files: { "main.flet": "…" }, stdin, caps, budget, outputLimit, trace }`, or the
older `{ source }`) and writes a result (`{ ok, exitCode, reason?, stdout, stderr, stdoutTruncated, instructions,
diagnostics, timings, values? }`). Numbers out of range are clamped, then refused by the validation.

## Examples

`CodeRunExampleReader` reads three forms:

- a folder: `main.flet`, other `.flet` files, `expected.txt`, `stdin.txt`, and `example.json` (`id`, `files`,
  `expected`, `expectExit`, `expectCodes`, `caps`, `tiers`, `stdin`, `values`, `run`, `reason`, `budget`,
  `packages`; an unknown field is an error);
- a `coderun-examples/1` manifest, what a site's build writes for the examples it embeds;
- Markdown: a ```` ```froglet run ```` fence and its ```` ```output ```` block, with the words of
  Docs/PUBLISHING.md (`exit=`, `expect=`, `caps=`, `budget=`, `norun`, `values=off`).

`CodeRunExpectation` says what is wrong with a result: not run, a runner failure, a missing expected code, another
exit code (0 when nothing else is said), another output (line ends and trailing blanks aside).

`frog examples check [path…] [--tiers vm,il,native] [--json] [--output report.json]` checks them all; its report
format is `coderun-check/1`.
