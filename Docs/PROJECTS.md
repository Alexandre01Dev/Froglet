# Creating and setting up a project

`frog new` creates a project and `frog config` changes its settings afterwards. Both go through one model of the
manifest (`Froglet.Packages/Projects`), and so will the project window. A setting therefore has the same name, the same
choices and the same checks wherever you change it. Hand edits stay too: comments, blank lines, alignment, order and
line endings are kept, and only the entry a change owns is rewritten.

## 1. A new project in two minutes

In a terminal, `frog new` without a name asks its questions one at a time. Each has a default in brackets; Enter
takes it.

```text
$ frog new
? Name of the project
  owner.name (ada.weather), or one word · the folder takes the last part
  [my_project] › ada.marsh

? What are you making?
   1 ● Application       a program, a reusable module and its test
   2 ○ Library           a library to publish, with a try-out and a test
   3 ○ Game              a game loop in the terminal, rules kept apart and tested
   4 ○ Web site          a web site served by the http module
   5 ○ Language package  a language for editors (.froglet/languages/<id>), served by froglet-lsp
  [app] › game

? Where does it run?
  numbers or names, separated by commas
   1 ● VM      the bytecode virtual machine: starts at once, the debugger's target
   2 ○ IL      typed .NET IL: fast, for long-running programs
   3 ○ Native  C compiled by the system's compiler: a program or a library with no runtime to install
   4 ○ Web     JavaScript for browsers (frog build --target web)
  [vm] › 1,3

? Give it a window? (.fletx components with MOSS styles)
  [y/N] › y
…  (platforms, what it may never use, license, packages)

The same without questions:
  frog new ada.marsh --kind game --targets vm,native --ui --platforms desktop --forbid net,ffi --license Apache-2.0
```

The last line is the point of the wizard. It shows the command that makes the same project with no questions, ready
for a script, a README or CI. The test suite checks that both give byte-for-byte the same files.

| Flag | What it sets | Default |
|---|---|---|
| `--kind app\|lib\|game\|site\|language` | the template | `app` |
| `--targets vm,il,native,web` | where it runs (`targets` in the manifest) | `vm` (`web` for a site) |
| `--ui` / `--no-ui` | an interface: `ui/app.fletx` and `ui/app.moss` | none |
| `--platforms windows,linux,desktop,…` | what it ships on | the machine it is built on |
| `--forbid net,process,…` | capabilities nothing in the project may use, dependencies included | none |
| `--license <spdx> \| none` | the license | `MIT` |
| `--description "…"` | one sentence | the kind's own |
| `--dep frogengine.gpu[@^1.2.0]` (repeatable) | packages added with `frog add` once it exists | none |
| `--extension .toy` | a language package's file extension | `.<name>` |
| `--json` | prints what was made as JSON | |
| `--base-dir <folder>`, `--trusted-form` | with `--from-json`: the folder the project goes under (the one frog was started in by default); `--trusted-form` is for a script that owns its input and lets the JSON's `location`, `trustGenerator` and Git dependencies count (without it they are ignored or refused: the form is a window's page text) | |
| `--from-json` | reads the answers as JSON on stdin (§4) | |
| `--gui` | asks them in the project window instead (`frog config --gui` opens it on an existing project) | |

`frog new ada.marsh` with only a name still works as before: an application, every answer at its default. The
package is `ada.marsh` ([PACKAGES.md](PACKAGES.md#package-names)) and the folder `marsh`, its last part, under
which a package's files sit. A single word (`frog new marsh`) is a name from before owners: still read, and also the
folder's name.

## 2. Changing settings afterwards: `frog config`

Inside a project (`--root <folder>` from elsewhere):

```bash
frog config                          # a menu: pick a setting, change it, `a` shows the advanced ones
frog config list [--advanced]        # every setting and its value, by section
frog config get license
frog config set version 0.2.0
frog config set targets vm,native
frog config add forbid process       # one more item of a list
frog config remove forbid process
frog config unset license            # back to its default: the entry is removed
frog config set app.orientation portrait
```

The sections are General, Build, Safety, Dependencies, Application and Advanced. Advanced holds natives, language
packages, the registry, the language edition, and each platform's settings (`windows.*`, `ios.*`, …).

What `frog config` will not do:

- **Write a value the setting refuses.** It says why and writes nothing: `'jvm' is not a choice of Targets: vm, il,
  native, web.` A misspelt setting gets the nearest one suggested.
- **Write a manifest the compiler would refuse.** The new text is read back by the compiler's own reader before
  anything is saved. A setting this frog's compiler does not read yet is listed as unavailable and refused.
- **Edit dependencies itself.** Dependencies go through `frog add` / `frog remove`, so they are resolved, granted and
  installed as usual.

Each change is written atomically: the new manifest goes to a temporary file that then replaces the old one.

Two advanced settings of the Safety section:

- **Fine grants** (`grant`) are `capability` statements, one for each of net, fs, fs-read and env (FROGLET_SPEC.md
  §15.4.8). `frog config set grant net api.example.org:443 env HOME, FROG_*` writes two: each capability's name starts
  one. Servers and folders are written as strings, a variable as a name when it is one. A name alone grants all.
- **The mod policy** (`mods.*`, [MODS.md](MODS.md)) is read by the game's host, which registers
  `FrogModPolicyDirective`, and not by frog's own compiler, which refuses a `mods` block. `frog config` leaves it out
  of its lists (`"available": false` in the JSON) and writes none of it: the project would no longer pass `frog check`.

## 3. What it looks like in the file

`frog new` starts from an empty project block in `project.pad` and writes each setting with the same writer
`frog config` uses. A new project's manifest is exactly what editing an empty one would give:

```froglet
// project.pad: the manifest of 'ada.marsh'. Edit it by hand or with frog config;
// either way your comments stay.
project ada.marsh {
    version = "0.1.0"
    froglet = "0.1"
    description = "A Froglet game"
    license = "Apache-2.0"
    targets vm, native
    platforms desktop
    startup = "main.flet"
    include std
    forbid net, ffi
}
```

A new entry goes after the last entry that comes before it in the usual order, at its neighbours' indentation. An
inline block (`dependencies { frogengine.gpu = "^1.2.0" }`, whose dotted key is read as one name) stays inline. A
block that a removal empties goes away unless it holds a comment. [MANIFEST.md](MANIFEST.md) lists every key. A project whose manifest is still `froglet.fletproj`
is edited in that file, under that name.

## 4. For tools: the JSON protocol (version 1)

The project window, and any other tool, talks to the same model through `frog` rather than editing the file:

- `frog config schema --json` gives every setting, with its section, kind, choices, help and default.
- `frog config list --json` gives the same with each value: `{"version": 1, "manifest", "directory", "sections",
  "settings": [{"id", "section", "label", "help", "kind", "storage", "advanced", "available", "openChoices",
  "default", "choices", "value": {"text" | "items" | "entries"}}]}`.
- `frog config apply --json` reads changes on stdin, either `[{"id": "license", "op": "set", "value": {"text":
  "MIT"}}, {"id": "forbid", "op": "add", "item": "net"}]` or `{"changes": […]}`. The ops are `set`, `unset`, `add`
  and `remove`. They are applied all together or not at all, and the state is printed back.
- `frog new --from-json` reads `{"name": "ada.pond", "kind": "game", "targets": ["vm"], "ui": true, "platforms": [],
  "forbid": ["net"], "license": "MIT", "description": "…", "dependencies": ["frogengine.gpu@^1.2.0"], "extension": ".toy"}`.
  Every field but the name may be left out; `"license": null` writes none.

Both readers refuse unknown fields, take at most 64 KiB and 256 changes, and exit with 1 and a message on stderr
when they refuse. A tool should show `available: false` settings greyed out.

## 5. The project window

`frog new --gui` and `frog config --gui` open the project window: a FLETX and MOSS app (`Tools/ProjectWindow`, no
JavaScript) that FrogLight runs natively as a trusted app. frog looks for FrogLight beside itself, then in
`FROG_FROGLIGHT`, on the PATH, then in `~/.frog/bin`, and for the window in a `project-window/` folder beside frog,
beside FrogLight, in `~/.frog` , `~/.frog/bin` or `~/.frog/share`, then in `FROG_PROJECT_WINDOW`. A developer's run
(`FROG_DEV=1`) takes `FROG_FROGLIGHT` and `FROG_PROJECT_WINDOW` first and may add FrogLight arguments with
`FROG_PROJECT_WINDOW_ARGS`; without `FROG_DEV=1` that variable is ignored (it comes after the fixed arguments, so it
could replace the frog the bridge runs). FrogLight's release archive carries that folder
(`build-release.sh --project-window <rid>=<site>`), so `frog setup --only froglight` installs it; `frog doctor` says
whether it is there. Without FrogLight or the window, frog says so and the terminal wizard asks the same questions.

The window changes nothing itself. FrogLight grants it, and only it, the native module `std.project` (`--grant
project`, which a web page never gets) bound to the frog executable that started it and the folder it started in. That
module runs that frog with a fixed list of invocations � the JSON protocol above (`config schema|list|apply --json`,
`new --from-json --json`) � never a shell, never arguments the window writes. The grant limits what the bridge does,
not what the window's native code could do: like any native app, the window runs with the user's rights, and is
trusted because it ships with frog. When it closes, frog prints what the terminal would have (the files created, or
the settings changed) and exits with 0, or with 1 when FrogLight failed.

## 6. Extensions and libraries, and `frog install --gui`

The project window is a browser: at the left the sections and categories, in the middle a searchable grid or list, at
the right the details and, for a project type, the project's name, place and questions. `frog install --gui` opens it on
the extensions and libraries (the search box focused) in the folder you are in; inside a project it can add a library
(`frog add`).

| Command | What it does |
|---|---|
| `frog install --gui` | opens the browser on Extensions and Libraries |
| `frog install <owner.name \| file.frogpkg> [--yes]` | installs an extension: `frog extension install` |
| `frog install` | installs the project's dependencies, as before |
| `frog extension list \| search \| inspect \| install \| update \| enable \| disable \| remove [--json]` | the extension store |
| `frog extension pack <folder> [--output file.frogpkg]` | checks `frog-extension.json` and packs the folder |
| `frog search <text> [--json] [--kind libraries\|extensions\|packs\|bundled]` | the toolchain's and the registry's packages |
| `frog info <package> [--json]` | one package: versions, license, dependencies, capabilities |

An extension (`frog-extension.json` at the root of a `.frogpkg`) adds project types, examples and apps, kits that show a page in
another language (`kits`, for `frog embed --for`: [embed.md](froglet/embed.md)), settings kept
in the project under `ext.<id>`, IDE detectors and a logo (PNG; an SVG without script is accepted but not shown). Core
frog knows no framework: with no extension installed the catalogue holds the core kinds and the examples shipped with
frog. Removing an extension takes its items away and keeps what projects stored. `Examples/Extensions/gamekit` (neutral)
and `Examples/Extensions/lilyframe` are real examples: `frog extension pack Examples/Extensions/gamekit`.
