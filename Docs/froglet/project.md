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
| `context(): Context` | nothing | `mode` (`"new"` or `"config"`), `directory` (the folder frog was started in, the project's for `"config"`), `folder` (the new project's folder frog was given, else `""`), `name` (a name to suggest, else `""`) |
| `schema(): Outcome` | `frog config schema` | the kinds of project and every setting, JSON |
| `settings(): Outcome` | `frog config list --json` | the project's settings and values (mode `"config"` only) |
| `apply(changes): Outcome` | `frog config apply --json`, `changes` on its input | the project's new state (mode `"config"` only) |
| `create(spec): Outcome` | `frog new --from-json --json [folder]`, `spec` on its input | what was created (mode `"new"` only; the folder is the launcher's, never the page's) |
| `close()` | nothing | closes the window; frog then says what was done |

An `Outcome` is `exit` (frog's exit code), `output` (its standard output, JSON when it succeeded) and `error` (its
standard error). A run frog refused is an `Outcome` with a non-zero `exit`, not a failure; a call the host refused
(not granted, wrong mode, unknown verb) fails with FLET3006.

## What the host does (LilyFrame)

- Runs the executable given by `--project-frog` and no other: an absolute path that exists, started directly (no
  shell), its arguments fixed by the verb, never taken from the page.
- Runs it in the folder given by `--project-dir`, with the page's text on its standard input (64 KiB at most), its
  output bounded (4 MiB), stopped after 120 seconds, without a console window.
- Writes one JSON line per successful `create` or `apply` to the file given by `--project-result`, which the
  launching frog reads when the window closes to print what the terminal wizard prints.
- Calls are synchronous: the window waits while frog runs.

## What the grant does not do

The `project` grant restricts what the bridge will run; it is not a sandbox. The window is a trusted native app
(`--grant froglet-native`): its native code runs with the user's rights and could do anything the user can. FrogLight
grants `project` only to an app (`--app`), only by name on its command line, never from a manifest or a site.
