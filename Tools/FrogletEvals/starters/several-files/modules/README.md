# several-files/modules

A project of three modules: `main.flet` imports `lobby/api.flet` and `lobby/core.flet` by their dotted names
(`lobby.api`, `lobby.core`). `export` is seen by everyone, `internal` by this project only, nothing by this file only.

Run: frog run main.flet

Change first: add a module under `lobby/`, `export` what `main.flet` needs, and `import lobby.<file>.{Name}`.
A folder is a part of the name: `lobby/core.flet` is `lobby.core`.
