# canon.process

The running program and the ones it starts.

- `args()`, `exit(code)`, `pid()`, `executablePath()`, `env(name)`, `setEnv`, `envAll()`, `cwd()`, `setCwd`.
- `writeOut`, `writeOutLine`, `writeErr`, `writeErrLine`, `readLine()`, `readAll()`, `isTerminal(stream)`.
- `monotonicNanos()`, `wallMillis()`, `sleepMillis(ms)`.
- `Command("git").arg("status").cwd(dir).output()` gives the exit code, stdout and stderr; `spawn()` gives a
  `Child` to write to, read from, wait for or kill; `run(program, arguments)` is the short form.

```froglet
import canon.process.{Command};

match (Command("git").args(["rev-parse", "HEAD"]).output()) {
    Ok(result) => { print(result.stdout); },
    Err(error) => { print(describeError(error)); }
}
```
