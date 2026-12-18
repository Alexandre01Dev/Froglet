# std.unbound

Source: Bundled/std.unbound/project.pad. Scalpel's line to unbound-electron: probe an Electron app, start its code, read its events, stop it. Modules: `std.unbound`. Capabilities: process.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Unbound/StandardUnboundModule.cs (Froglet.StandardLibrary.Unbound.StandardUnboundModule: the Froglet text it generates, exported declarations):

- `fun available(): Bool`: Whether this program may run unbound-electron: false in a web build, without a host, or where the host did not grant it. Every other function fails with FLET3006 when this is false.
- `fun probe(bundle: String): String`: What the app in `bundle` (the folder holding its executable) holds: JSON `{ "kind": "asar"|"folder", "path", "resources", "files", "bytes" }`, or `{ "problem": "<why>" }`.
- `fun start(request: String): String`: Starts a run: `request` is JSON `{ "id": Int, "bundle": String, "settings": { "args": [String], "env": { String: String } } | null, "vscode": Bool }`. Answers `{"ok":true}` at once (the run's events come through `poll`), or fails with FLET3006 when refused.
- `fun poll(): String`: The events queued since the last poll, oldest first, as a JSON list (`unbound-started`, `unbound-log`, `unbound-exit`, `unbound-failed`).
- `fun stop(id: Int)`: Stops the run `id`: its whole process tree ends, its scratch folder is removed once it has exited.

No verified example includes this package.
