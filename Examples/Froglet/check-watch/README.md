# frog check --watch: check again on each save

`frog check --watch` checks the project once, then again each time one of its files is saved, and prints only what
changed: the diagnostics that are new, fixed or moved, and one status line. A save inside a function body checks that
file alone; a changed declaration also checks the files that import it; the other files are read without their
function bodies. It never writes a file: a repair is shown (`write:`), not applied. Ctrl+C stops it.

This project has three modules: `main.flet` imports `shapes.flet` and `labels.flet`.
`Tools/FrogCliSelfHost/tests/Watch.sh` runs every step below on a copy and checks the lines; times vary.

```bash
cp -R Examples/Froglet/check-watch /tmp/check-watch && cd /tmp/check-watch
frog run main.flet
```

```
total area: 12
```

## For a person

```bash
frog check --watch
```

The first check, whole:

```
watch: watching 4 files under /tmp/check-watch (Ctrl+C to stop); checked in 11 ms: 0 error(s), 0 warning(s) (no change)
```

In another terminal (or the editor), `main.flet`'s last line made `print(label("total area", total(rects)).size())`:

```
  new   error FLET1218 main.flet:6:... Type 'String' has no method 'size'. ...
        write: ...
watch: main.flet changed; 1 of 4 files checked in 6 ms: 1 error(s), 0 warning(s) (1 new, 0 fixed, 0 moved)
```

## For an agent

```bash
frog check --watch --format agent
```

One line per diagnostic that changed, `+` new, `-` fixed, `~` moved (the same file, code and message at another
place), then `watch key=value ...`:

```
watch changed=started checked=4/4 ms=11 compile_ms=11 errors=0 warnings=0 new=0 fixed=0 moved=0
+ /tmp/check-watch/shapes.flet:5:17 FLET1215 Cannot assign a value of type 'String' to variable 'wrong' of type 'Int'.
watch changed=shapes.flet checked=1/4 ms=10 compile_ms=10 errors=1 warnings=0 new=1 fixed=0 moved=0
~ /tmp/check-watch/shapes.flet:6:17 FLET1215 Cannot assign a value of type 'String' to variable 'wrong' of type 'Int'.
watch changed=shapes.flet checked=1/4 ms=10 compile_ms=10 errors=1 warnings=0 new=0 fixed=0 moved=1
```

The first step adds `Int wrong = "area";` inside `area`'s body (1 of 4 files checked: no other file sees a body); the
second adds a line above it (moved). Changing `label`'s parameter to `Int` checks `labels.flet` and `main.flet`, which
imports it, and reports the call in `main.flet`. `project.pad`, a style, page or interface file, a file added or
removed, or a parse error make the next check whole. `--verbose` adds the compiler's phase times; `--warnings` shows
warnings too.

## Limits

- Between whole checks, the analyses across functions (moves, reference aliases, workers) do not see the bodies of the
  files that were not checked again; the next whole check does.
- A function with no return type whose body returns a value keeps its body in the other files (its type comes from
  the body), so a large one costs its check each time.
- Files are polled every 100 ms (longer when reading them takes more than a fifth of that), not watched by the system:
  any editor's save is seen.

On Windows, the same commands in PowerShell (not run: no Windows native frog was at hand):

```powershell
Copy-Item -Recurse Examples\Froglet\check-watch $env:TEMP\check-watch; Set-Location $env:TEMP\check-watch
frog check --watch --format agent
```
