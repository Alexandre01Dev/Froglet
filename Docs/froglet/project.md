# std.project: the project window's line to frog

`std.project` lets frog's project window (`frog new --gui`, `frog config --gui`) ask the frog that opened it to read,
create and change a Froglet project. It runs nothing else: the host that answers it starts only that frog, only with
the fixed invocations below, in the folder frog gave it.

```flet
include std.project as project;

if (project.available()) {
    const here = project.context();
    if (here.mode == "new") {
        const done = project.create("{\"name\":\"demo\",\"kind\":\"app\"}");
        if (done.exit == 0) { project.close(); }
    }
}
```

## Who answers

| Where | What answers | Without it |
|---|---|---|
| a native library (`frog build --lib`) attached to a page | the page host, operation 191 ([c-abi.md](c-abi.md)); LilyFrame's host answers only an app launched with FrogLight's `--app --grant froglet-native,project` and `--project-frog <absolute path of frog>` (never a manifest's request, never a site's page, never inferred) | FLET3006 |
| the virtual machine and typed IL | the `IFletProjectHost` the host installs on `NativeProjectModule` (`std` registers one that refuses) | FLET3006 |
| a web build | nothing: a page in a browser cannot run frog | FLET3006 |

`available()` says beforehand whether calls will be answered. The module stands for the `process` capability (it has a
program started): an application requests it with `capability process "why"` in `froglet.fletproj` (FLET4202
without it).

## Functions

| Function | Runs | Answers |
|---|---|---|
| `available(): Bool` | nothing | whether this program may run frog |
| `context(): Context` | nothing | `mode` (`"new"`, `"config"` or `"browse"`), `project` (whether a project is open: where `libraryAdd` adds), `directory` (the folder frog was started in, the project's for `"config"`), `folder` (the new project's folder frog was given, else `""`), `name` (a name to suggest, else `""`) |
| `schema(): Outcome` | `frog config schema` | the kinds of project and every setting, JSON |
| `settings(): Outcome` | `frog config list --json` | the project's settings and values (mode `"config"` only) |
| `apply(changes): Outcome` | `frog config apply --json`, `changes` on its input | the project's new state (mode `"config"` only) |
| `create(spec): Outcome` | `frog new --from-json --json [folder]`, `spec` on its input | what was created (mode `"new"` only; the folder is the launcher's, never the page's: frog ignores the form's `location`, `trustGenerator` and Git dependencies unless `--trusted-form`, and puts the project under the folder it was started in or `--base-dir`) |
| `close()` | nothing | closes the window; frog then says what was done |

An `Outcome` is `exit` (frog's exit code), `output` (its standard output, JSON when it succeeded) and `error` (its
standard error). A run frog refused is an `Outcome` with a non-zero `exit`, not a failure; a call the host refused
(not granted, wrong mode, unknown verb) fails with FLET3006.

## What the host does (LilyFrame)

- Runs the executable given by `--project-frog` and no other: an absolute path that exists, started directly (no
  shell), its arguments fixed by the verb, never taken from the page.
- Runs it in the folder given by `--project-dir`, with the page's text on its standard input (64 KiB at most), its
  output bounded (4 MiB), stopped after 120 seconds, without a console window.
- Writes one JSON line per successful `create`, `apply`, `library-add` or `extensions-*` run to the file given by `--project-result`, which the
  launching frog reads when the window closes to print what the terminal wizard prints.
- Calls are synchronous: the window waits while frog runs.

## What the grant does not do

The `project` grant restricts what the bridge will run; it is not a sandbox. The window is a trusted native app
(`--grant froglet-native`): its native code runs with the user's rights and could do anything the user can. FrogLight
grants `project` only to an app (`--app`), only by name on its command line, never from a manifest or a site.

### Browsing: catalogue, extensions, libraries (added 7 December 2026)

| Function | Runs | Answers |
|---|---|---|
| `catalog(): Outcome` | `frog new --catalog --json` | categories, items (core kinds, examples, an extension's project types and examples, with logos and questions) and the detected IDEs (mode `"new"`) |
| `ides(): Outcome` | `frog doctor --ides --json` | the IDEs found |
| `openIde(id): Outcome` | `frog config open-ide <id> --root <created>` | opens the project created in this window; frog, not the window, starts the IDE |
| `librarySearch(kind, query): Outcome` | `frog search --json [--kind k] [query]` | bundled packages and the registry's: `kind` is `""`, `libraries`, `extensions`, `packs` or `bundled` |
| `libraryInfo(name): Outcome` | `frog info --json <name>` | one package: versions, license, dependencies, capabilities, modules |
| `libraryAdd(spec): Outcome` | `frog add <name>[@range]` in the window's project | needs a project (config window, one frog found around its folder, or the one made here) |
| `extensionsList()`, `extensionsSearch(q)`, `extensionsInspect(source)`, `extensionsInstall(source)`, `extensionsUpdate(id)`, `extensionsEnable(id)`, `extensionsDisable(id)`, `extensionsRemove(id)` | `frog extension <verb> --json …`; install is `frog extension install --yes --expect-integrity <integrity of the inspection> <name@version>`, update is `frog extension update --check --json <id>` to see the new version, then `frog extension update --yes --expect-integrity <integrity> <id>` | the extension store |
| `pickFolder(default)`, `pickExtension()` | the system's dialogs | a folder, a `.frogpkg` file |
| `openUrl(url)` | the system's browser | only `https://` addresses |

Arguments are validated before anything runs: a package or extension is `name` or `owner.name`, optionally `@range`,
lower-case letters, digits, `_`, `-` and `.`, never starting with `-`; a search query is one line that does not start
with `-`. An extension is installed from a registry package name, or from a `.frogpkg` path the user chose in this
window's file dialog (`pickExtension` remembers it): any other path or URL is refused. The window shows what the
extension holds (`frog extension inspect --json`, or `update --check --json` for an installed one) and asks for trust
before it calls `extensionsInstall` or `extensionsUpdate`; the host cannot ask, so it passes `--yes` with
`--expect-integrity` set to the integrity of what the window showed, and frog refuses `--yes` on a registry package
without one and anything that is not exactly that archive. An update is for one extension. A registry archive is also
checked against its index (its integrity, its signature) before it is unpacked. An IDE an extension declares is listed
only if it is an installed program (never a file of the extension), and is started only after the user allowed it, in a
terminal (`frog config open-ide <id>` asks); the window cannot.

## Decision Q25 (answered by the user on 7 December 2026: yes)

FrogLight gets the `project` grant: with `--app` only, by name only, running only the frog given at launch with the
fixed invocations above, in the folder given. The grant limits the bridge, not the window's native code. Answered "yes"
on 2026-12-07 (the question was open until 2026-12-10).
