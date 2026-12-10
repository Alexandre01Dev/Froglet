# canon.log

Structured logging: levels (`Trace` to `Error`), fields on each line, child loggers that add their own fields, and
sinks that write text or JSON lines to stderr, stdout, a file or memory (for tests).

```froglet
import canon.log.{Logger, Entry, Level, LogFormat};

var log = Logger(Level.Info).toStderr(LogFormat.Text);
log.at(Level.Info).field("files", 120).field("folder", "src").write("scan done");
// 2026-12-10T09:30:00.000Z INFO  scan done files=120 folder=src
var job = log.withField("job", "lines");
job.at(Level.Warn).field("path", "a b.txt").write("cannot read");
// 2026-12-10T09:30:00.001Z WARN  cannot read job=lines path="a b.txt"
job.info("finished");
```

On the VM and IL, fields can also be given as a map: `log.write(Level.Info, "scan done", {"files": 120})` and
`log.with({"job": "lines"})`. The native tier does not read a map of any value type yet, so `at(…).field(…)` and
`withField` are the forms for every tier.
