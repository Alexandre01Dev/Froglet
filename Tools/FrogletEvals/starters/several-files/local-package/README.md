# several-files/local-package

An application (`app/`) using a package kept next to it (`lobby/`), declared in `app/project.pad` as
`dependencies { lobby { path = "../lobby" } }`. The package lists what others may import in `api { modules }`.

Run: cd app && frog run main.flet

Change first: rename `lobby` to your package in both `project.pad` files and in the imports of `app/main.flet`.
The first run writes `app/frog.lock` and `app/.frog/`; the resolver's messages go to standard error.
