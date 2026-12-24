# frog audit: what a project trusts without checking

The compiler checks the types, the nulls and the calls of Froglet code. It cannot check what the code hands to
something else: a C function's signature, a Java or Python call, a capability the project asks of the system, a check
turned off. `frog audit` lists those, file and line, so that a reviewer reads them first; `audit.lock` records the
list a reviewer accepted, and `frog audit --strict` fails when something new appears.

This project calls the C library's `cbrt` (`geometry.flet`), lets the code load `m`, reads files (`capability fs-read`,
`include std.fs`) and turns off a shortcut (`syntax.deny`). What the page "What Froglet guarantees, and what it does
not" (`Docs/froglet/guarantees.md`) says the compiler checks is everything else.

Every command below runs in this folder, copied to `/tmp/audit-demo` (the first line names the folder). The outputs are
the ones `Tools/FrogCliSelfHost/tests/Audit.sh` compares with what the frog written in Froglet prints.

```bash
rm -rf /tmp/audit-demo && cp -R Examples/Froglet/audit /tmp/audit-demo && cd /tmp/audit-demo
frog check main.flet
```

<!-- output: check -->
```
OK main.flet (2 functions, 26 instructions)
exit 0
```

## The list

```bash
frog audit
```

<!-- output: human -->
```
frog audit: /tmp/audit-demo
What this project trusts without checking. Review these first: the compiler checks the rest.

Foreign code, called without Froglet's checks (extern, files of other languages, interface files): 1
  geometry.flet:3  extern "m" fun cbrt(x: Float): Float

Native libraries project.pad lets the code load: 1
  project.pad:4  native m

What project.pad asks of the system (capabilities, interop): 1
  project.pad:5  capability fs-read "."

Host modules the code uses that reach outside the program: 1
  main.flet:3  std.fs (capability fs)

Checks turned off or changed (@allow, edition, contracts, syntax, extensions, fix): 1
  project.pad:6  syntax.deny shortcuts.repeat
  (frog fix never applies a repair to check: it prints it as `to check`, so none is recorded here)

Dependencies and their versions: none

audit: 5 items, no audit.lock
exit 0
```

A file of another language is listed where it is imported, wherever the module that imports it is, in the packages that are folders too. The files that go into
the program with it, such as the `.c` of a header, have a line each: `goes with <file>`.

For an agent, one line per item: the section, the place, the item.

```bash
frog audit --format agent
```

<!-- output: agent -->
```
foreign geometry.flet:3 extern "m" fun cbrt(x: Float): Float
native project.pad:4 native m
capability project.pad:5 capability fs-read "."
reaches main.flet:3 std.fs (capability fs)
checks project.pad:6 syntax.deny shortcuts.repeat
audit: 5 items, no audit.lock
exit 0
```

## The list a reviewer accepted

`--update` writes `audit.lock` beside `project.pad`: each item without its line number, sorted, so that moving code
changes nothing. Commit it with the code. `--strict` then exits 0 while nothing new appears.

```bash
frog audit --update
```

<!-- output: update -->
```
wrote /tmp/audit-demo/audit.lock (5 items)
exit 0
```

```bash
frog audit --strict --format agent
```

<!-- output: strict -->
```
foreign geometry.flet:3 extern "m" fun cbrt(x: Float): Float
native project.pad:4 native m
capability project.pad:5 capability fs-read "."
reaches main.flet:3 std.fs (capability fs)
checks project.pad:6 syntax.deny shortcuts.repeat
audit: 5 items, 0 new since audit.lock, 0 gone
exit 0
```

A second C function, added without review: `--strict` names it and exits 1 (a CI step fails there). An item that
disappeared is listed as `audit.lock gone ...` and does not fail.

```bash
printf '\nexport extern "m" fun floor(x: Float): Float\n' >> geometry.flet
frog audit --strict --format agent
```

<!-- output: new -->
```
foreign geometry.flet:3 extern "m" fun cbrt(x: Float): Float
foreign geometry.flet:9 extern "m" fun floor(x: Float): Float [new]
native project.pad:4 native m
capability project.pad:5 capability fs-read "."
reaches main.flet:3 std.fs (capability fs)
checks project.pad:6 syntax.deny shortcuts.repeat
audit: 6 items, 1 new since audit.lock, 0 gone
frog audit --strict: 1 item(s) not in audit.lock: review them, then frog audit --update.
exit 1
```

## What is listed

| Section | Items |
|---|---|
| `foreign` | `extern` functions, handles and constants (one line each, a block's library named), `import java`, `import python`, `import c`, an import or an include that finds a C, Rust, Python, Java or C# file, `interop` lines, `.fleti` interface files |
| `native` | `native` libraries and `native lib` files of `project.pad` |
| `capability` | `capability` / `capabilities` lines (their words as written), `interop` in `project.pad` |
| `reaches` | `include` / `import` of a host module that has a capability (`std.fs`, `std.process`...), in the code or in `project.pad` |
| `checks` | `@allow(CODE, reason:)`, `edition`, `contracts`, `syntax`, `syntax.deny`, `extensions`, `fix` settings; a file that does not parse (read only in part) |
| `dependency` | `project.pad`'s dependencies (both formats), `frog.lock`'s exact versions and the capabilities granted to each package, a library folder with its own `project.pad` |

Not listed, by design: `frog fix` never applies a repair marked `to check` (it prints it), so there is no such repair to
record; casts (`as`) are checked when they run (FLET2012), so none is unchecked. Hidden folders (`.frog`), `build`,
`bin`, `obj`, `node_modules` and library folders with their own `project.pad` are not read: audit a library on its own.

On Windows, the same commands in PowerShell (not run: no Windows native frog was at hand):

```powershell
Copy-Item -Recurse Examples\Froglet\audit $env:TEMP\audit-demo; Set-Location $env:TEMP\audit-demo
frog audit
frog audit --update
frog audit --strict --format agent
```
