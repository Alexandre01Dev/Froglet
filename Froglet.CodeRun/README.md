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
  `packages`, `command`; an unknown field is an error);
- a `coderun-examples/1` manifest, what a site's build writes for the examples it embeds;
- Markdown: a ```` ```froglet run ```` fence and its ```` ```output ```` block, with the words of
  Docs/PUBLISHING.md (`exit=`, `expect=`, `caps=`, `budget=`, `norun`, `values=off`, `tiers=vm,il` as in
  `example.json`, and `frog=`, `file=`).

`CodeRunExpectation` says what is wrong with a result: not run, a runner failure, a missing expected code, another
exit code (0 when nothing else is said), another output (line ends and trailing blanks aside).

`frog examples check [path…] [--tiers vm,il,native] [--json] [--output report.json]` checks them all; its report
format is `coderun-check/1`.

### Command examples

An example can run a frog command on its files instead of running its program, so that a page about frog's tools
shows what frog prints, checked: `"command": "check main.flet"` in `example.json` or a manifest entry (or a list of
words; a leading `frog` is allowed), `frog=check,main.flet` on a Markdown fence (with `file=tavern.dlg` to name the
block's file). `CodeRunCommands` holds the rules:

- the commands are `check`, `test`, `explain` and `lower`: they read files and print; none installs, publishes,
  logs in or writes outside its folder;
- a word is letters, digits and `. _ - / = , @ +`, and names no path outside the example's folder (`..`, a root);
- the files are every file of the folder, in its subfolders too (a language's `.froglet/languages/…`), its own
  `example.json`, `expected.txt` and `stdin.txt` aside: at most 64, 1 M characters in all, relative paths of
  letters, digits and `. _ -`; it needs no `main.flet`;
- it takes `expected`, `expectExit`, `expectCodes`, `stdin`, `run`, `reason` and `id`, and no `caps`, `packages`,
  `budget` or `tiers`: frog runs the command as a reader would.

`frog examples check` writes the files in a scratch folder and runs this frog there with the command's words, colours
off and its errors written to its standard output (`FROG_STDERR_TO_STDOUT=1`), so the output is the terminal's, in
order; the example's input is its standard input; past 2 minutes it is stopped. The output is compared as a
program's is, after `CodeRunCommands.Masked`: the scratch folder's path reads `.` (or disappears before a file's
name), and a duration (`33 ms`, `1.2 s`) matches any other. Each expected code must appear in it as a word; the exit
code is 0 unless codes alone are given. A failure names the first line that differs. The report's tier is `frog`.

`frog test` runs the example's code with frog's own host, as on a reader's machine, not in a page's sandbox: command
examples are for a docs site's own pages, run by its CI. A page shows the command and its expected output, without
Run; frogpkg's package pages show a `frog=` block as code, and `frog publish` warns and leaves it to
`frog examples check`.
