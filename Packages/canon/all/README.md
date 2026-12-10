# canon.all

Froglet Canon, the base library of Froglet: one pack that adds every member.

| Package | What it holds |
|---|---|
| `canon.text` | StringBuilder, StringView, split/join/format, integers and floats, Base64, hex |
| `canon.path` | paths in POSIX and Windows styles |
| `canon.fs` | files, streams, lines, folders, metadata, temporary files |
| `canon.process` | arguments, exit, environment, standard streams, clocks, child processes |
| `canon.cli` | flags, options, positional arguments, sub-commands, help |
| `canon.log` | levelled, structured logging in text or JSON |
| `canon.test` | assertions, snapshots, a suite runner |
| `canon.sys` | frogsys, the Rust layer under them (not imported directly) |

`frog add canon.all` adds them all; a program imports the members (`import canon.fs.{File};`), never the pack.

Errors are `Result` values with one enum per module (`FsError`, `ProcessError`, `TextError`, `CliError`), resources
are `Disposable`, functions that may find nothing have an `…OrNull` form.
