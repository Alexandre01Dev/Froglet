# lines

Froglet Canon's example tool: counts the lines of the files under a folder, by extension.

```
frog run -- [options] [folder]          (frog run --native, --il: the same)

  -e, --ext <EXT>        count only this extension (repeatable)
  -s, --skip <NAME>      a folder name not to enter (repeatable; default: target bin obj node_modules)
  -a, --hidden           also enter names that start with a dot
  -t, --top <N>          show only the first N extensions
  -j, --json             write JSON instead of a table
  -v, --verbose          log what is skipped (to stderr)
  -l, --log-file <PATH>  also append the log to this file, as JSON lines
```

It uses canon.cli (arguments, help, errors), canon.fs (folders and bytes), canon.path, canon.log (levels, fields,
text and JSON sinks), canon.text and canon.process (`args()`, `exit()`). Exit codes: 0, 1 when a file could not be
read, 2 for a usage error.

`../run-lines.sh` publishes the canon packages to a local registry, installs this project from it and runs it on
the VM, the IL tier and natively.

Tests/Froglet.Tests/CanonExampleTests.cs runs it too, with every other folder of `Examples/canon`: on the three
tiers, over `sample/` with the arguments of `example.json`, its output compared with `expected.txt`.

Run `frog run -- --json --top 1 sample` from this folder after installing the dependencies.
Both formats limit the extension list. Table totals still cover all matching files.
The reader processes 8 KiB at a time and skips the entire file on any NUL byte.
An inaccessible entry produces a warning and exit status 1 after the other results are written.
