# Moving a project to owner.name

Packages are named `owner.name` (`frogengine.paged_map`), and that name is also their import path. Packages published
before owners had one segment (`paged_map`); they move to an owner, and their old names stay working for a while as
aliases. This sample shows the whole move on one machine, offline, with a folder registry:

```text
../libraries/text   the old package, name text 0.1.0
owned-text          its new home, name alice.text 0.2.0 (the same text.flet: only the name moves)
app                 an application written before the move: dependency text ^0.2, import text.{…}
```

`run.sh` builds `frog`, publishes both, marks `text` as moved (`frog registry move text alice.text`; on frogpkg an
administrator runs `frogpkg admin alias text alice.text`), then in `app`:

```text
$ frog install      + alice.text 0.2.0
                    warning: 'text' is an old name of 'alice.text' and is deprecated: it still installs, …
$ frog run          [hello]!!!
$ frog migrate --check      fails: text → alice.text in README.md, froglet.fletproj, main.flet
$ frog migrate      rewrites them, then installs: frog.lock pins alice.text and records no old name
$ frog run          [hello]!!!
```

What `frog migrate` rewrites:

- the manifest's `dependency` lines (`dependency text ^0.2` → `dependency alice.text ^0.2`);
- the first segment of every `import` and `include` path in the project's `.flet` files
  (`import text.{bracket}` → `import alice.text.{bracket}`; `include "text.flet"` is a file and stays);
- the same in the `froglet` code blocks of its Markdown files (this app's README.md), since README examples run.

It leaves `.frog/`, `bin/`, `obj/`, hidden folders and nested projects alone. A library moving itself adds its
owner: `frog migrate --owner alice` turns `name text` into `name alice.text` and its own imports with it.

Everything happens in a temporary folder with a private `FROG_HOME`; `KEEP=1 ./run.sh` keeps the folder.
