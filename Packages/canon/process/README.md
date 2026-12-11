# canon.process

The running program and the ones it starts.

- `args()`, `exit(code)`, `pid()`, `executablePath()`, `env(name)`, `setEnv`, `envAll()`, `cwd()`, `setCwd`.
- `writeOut`, `writeOutLine`, `writeErr`, `writeErrLine`, `readLine()`, `readAll()`, `isTerminal(stream)`.
- `monotonicNanos()`, `wallMillis()`, `sleepMillis(ms)`.
- `Command("git").arg("status").cwd(dir).output()` gives the exit code, stdout and stderr; `spawn()` gives a
  `Child` to write to, read from, wait for or kill; `run(program, arguments)` is the short form.

```froglet
import canon.process.{Command, Child, Stdio, ProcessError, args, pid, monotonicNanos, describeError};

// A child fed through its standard input: sort exists on Linux, macOS and Windows.
fun sorted(lines: List<String>): Result<String, ProcessError> {
    using var child = Command("sort").stdin(Stdio.Pipe).stdout(Stdio.Pipe).spawn()? {
        for (line in lines) {
            child.write(line + "\n")?;
        }
        child.closeStdin()?;
        String text = child.readOut()? ?? "";
        Int code = child.wait()?;
        return Ok("${code} " + text.replace("\r\n", "\n").trim().replace("\n", ","));
    }
}

print(args(), pid() > 0, monotonicNanos() > 0);
match (sorted(["toad", "frog", "newt"])) {
    Ok(text) => print(text),
    Err(error) => print(describeError(error))
}
```

```output
[] true true
0 frog,newt,toad
```
