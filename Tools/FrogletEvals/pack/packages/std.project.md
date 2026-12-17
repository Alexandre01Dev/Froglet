# std.project

Source: Bundled/std.project/project.pad. The project window's line to frog: read, create and change a Froglet project, browse extensions and libraries. Modules: `std.project`. Capabilities: process.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Projects/StandardProjectModule.cs (Froglet.StandardLibrary.Projects.StandardProjectModule: the Froglet text it generates, exported declarations):

- `record Context { mode: String, directory: String, folder: String, name: String, project: Bool? }`: What the window was opened for: `mode` is "new" (a project to create), "browse" (extensions and libraries to find) or "config" (the project in `directory` to change); `directory` the folder frog was started in (the project's, for "config"); `folder` the new project's folder when frog was given one (relative to `directory`), else ""; `name` the name to suggest, else "".
- `record Outcome { exit: Int, output: String, error: String }`: What one run of frog said: its exit code (0 when it succeeded), its standard output (JSON when it succeeded) and its standard error (why it failed).
- `fun available(): Bool`: Whether this program may run frog: false in a web build, without a host, or where the host did not grant it. Every other function fails with FLET3006 when this is false.
- `fun context(): Context`: What the window was opened for.
- `fun schema(): Outcome`: `frog config schema`: the kinds of project and every setting, as JSON.
- `fun catalog(): Outcome`: `frog new --catalog --json`: categories, templates, examples, and detected IDEs (mode "new").
- `fun ides(): Outcome`: `frog doctor --ides --json`: detected IDEs (and Tadpole IDE availability).
- `fun openIde(ide: String): Outcome`: Launches `ide` on the project just created in this window (mode "new").
- `fun settings(): Outcome`: `frog config list --json` in the project's folder: its settings and their values (mode "config").
- `fun apply(changes: String): Outcome`: `frog config apply --json` with `changes` (a JSON list of changes) on its input (mode "config").
- `fun create(spec: String): Outcome`: `frog new --from-json --json` with `spec` (the project's answers, JSON) on its input (mode "new").
- `fun librarySearch(kind: String, query: String): Outcome`: `frog search --json [--kind k] [query]`: bundled packages and the registry's (`kind` is "" for all, or libraries, extensions, packs, bundled).
- `fun libraryInfo(name: String): Outcome`: `frog info --json <package>`: one package's versions, license, dependencies, capabilities.
- `fun libraryAdd(spec: String): Outcome`: `frog add <package>[@range]` in the window's project (a window opened in one, or after creating one).
- `fun extensionsList(): Outcome`: `frog extension list --json`: installed extensions and any load warnings.
- `fun extensionsSearch(query: String): Outcome`: `frog extension search --json [query]`: searches the configured registry for extensions.
- `fun extensionsInspect(source: String): Outcome`: `frog extension inspect --json <source>`: reads an extension's manifest before installing.
- `fun extensionsInstall(source: String, integrity: String): Outcome`: `frog extension install --yes --json --expect-integrity <integrity> <source>`: installs the extension that was inspected, and only that archive (`integrity` is the one `extensionsInspect` answered, `source` its `source`: the host reads both from the two lines).
- `fun extensionsUpdate(id: String, integrity: String): Outcome`: `frog extension update --yes --json --expect-integrity <integrity> <id>`: updates one registry-installed extension to the version that was inspected (`extensionsInspect` of its package), and only that archive.
- `fun extensionsUpdateCheck(id: String): Outcome`: `frog extension update --check --json <id>`: what the newest version of an installed extension would bring (read-only); its `integrity` is the one `extensionsUpdate` is given.
- `fun extensionsEnable(id: String): Outcome`: `frog extension enable --json <id>`: enables an installed extension.
- `fun extensionsDisable(id: String): Outcome`: `frog extension disable --json <id>`: disables an installed extension.
- `fun extensionsRemove(id: String): Outcome`: `frog extension remove --json <id>`: uninstalls an extension (project settings remain).
- `fun pickFolder(defaultPath: String): String`: Opens a native folder picker dialog (mode "new"); returns "" when cancelled.
- `fun pickExtension(): String`: Opens a native file picker for `.frogpkg` extension archives; returns "" when cancelled.
- `fun openUrl(url: String): Bool`: Opens an `https://` URL in the system browser.
- `fun close()`: Closes the window: the frog that opened it then says what was done.

No verified example includes this package.
