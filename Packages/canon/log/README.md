# canon.log

Structured logging: levels (`Trace` to `Error`), fields on each line, child loggers that add their own fields, and
sinks that write text or JSON lines to stderr, stdout, a file or memory (for tests).

```froglet
import canon.log.{Logger, Entry, Level, LogFormat, parseLevel};

// Logger(Level.Info).toStderr(LogFormat.Text) writes to the standard error at the wall clock's time; a memory sink
// and a fixed clock keep the lines to show them.
var log = Logger(parseLevel("info") ?? Level.Debug).toMemory(LogFormat.Text).fixedClock(1733823000000);
log.at(Level.Info).field("files", 120).field("folder", "src").write("scan done");
var job = log.withField("job", "lines");
job.at(Level.Warn).field("path", "a b.txt").write("cannot read");
job.info("finished");
job.debug("not written: below Info");
for (line in log.memoryLines()) {
    print(line);
}
```

```output
2024-12-10T09:30:00.000Z INFO  scan done files=120 folder=src
2024-12-10T09:30:00.000Z WARN  cannot read job=lines path="a b.txt"
2024-12-10T09:30:00.000Z INFO  finished job=lines
```

On the VM and IL, fields can also be given as a map: `log.write(Level.Info, "scan done", {"files": 120})` and
`log.with({"job": "lines"})`. The native tier does not read a map of any value type yet, so `at(…).field(…)` and
`withField` are the forms for every tier.
