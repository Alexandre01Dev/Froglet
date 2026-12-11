# Testing Froglet Canon

Canon's tests live in `Tests/Froglet.Tests`: `CanonExampleTests` runs every documented example (the README and
doc-comment blocks of `Packages/canon/`, the folders of `Examples/canon/`) and `CanonTests` the facts of each module,
all on the VM, the IL tier and natively, over frogsys built by cargo. Together they take about 40 minutes on a
loaded machine: run them in batches, each one `dotnet test` under about 10 minutes, with `scripts/run-canon-tests.ps1`.

```text
powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1                 # build once, then every batch
powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1 -List           # the batches
powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1 -Batch i18n     # one batch (or -Batch i18n,data)
powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1 -NoBuild        # the test project is built already
```

The script builds `Tests/Froglet.Tests` once (`-m:1`), then runs each batch with `--no-build -m:1`, one after the
other. Each batch writes `<batch>.log` (the console), `<batch>.trx` (the results the summary is read from) and
`<batch>.filter.txt` (its `--filter`) to `TestResults/canon-batches/<time>/` (`-LogDir` elsewhere), and the run ends
with a summary table (`summary.txt`): per batch its outcome, counts and duration. A batch past `-BatchTimeoutMinutes`
(11) is stopped (its process tree, by id) and reported as a timeout. The exit code is 0 when every batch passed.

frogsys is built by cargo once per test process. The script sets `FROGLET_CANON_TARGET_DIR` (`-CargoTargetDir`,
default `TestResults/canon-cargo-target`), which `CanonTests.Canon` builds into: only the first batch pays for the
build, the others find it done.

| Batch | Modules (pages and example folders) | CanonTests facts |
|---|---|---|
| `text` | text, path, sys, all; the two page-wide checks | text, path |
| `fs-process` | fs, process, cli, log; folder `lines` | fs, process, cli, log, exit |
| `test` | test | Suite, deep equality |
| `math-time` | math, time | math, time |
| `i18n` | i18n | i18n |
| `data` | data, regex; folder `csv-report` | json, csv, ini, toml, xml, regex |
| `crypto-compress` | crypto, compress | crypto, compress |
| `image` | image | image |
| `net` | net, http, ws, concurrent, db | net, http, ws, concurrent, db, TLS |
| `rest` | whatever no batch names (a package or test added later) | the same |

A new package needs no change to keep being tested: until a batch names it, `rest` runs it. Name it in a batch of
the script (and here) when it has its own tests. `Tests/Froglet.CodeRun.Tests/CanonBrowserExampleTests` (the pure
packages through the browser's runner) is another project, outside these batches.
