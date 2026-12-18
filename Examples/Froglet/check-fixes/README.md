# `frog check` repairs, then checks

`frog check` applies the repairs `frog fix` is certain of before it checks (the author's ruling of 2026-12-18): the
same rules, categories, limits and undoing as `frog fix`, on the project's own `.flet` and `.fletx` files. It prints
each change (`fixed <file>:<line> <code> <category> <rule>`, then `- old` and `+ new`) and one count line, then checks
the repaired files and reports what is left, with the exit code of what is left. A repair `frog fix` is not certain of
is not applied: it stays a hint (`write:`). This needs the frog written in Froglet (`Tools/FrogCliSelfHost`).

`main.flet` is written with four habits of other languages, each repaired by a rule of another category: `let mut`
(`syntax`), `if c {` in a project that denies `shortcuts.bare-condition` (`project.pad`), `Boolean` (`types`) and the
`size` of a List (`lists`). `tocheck.flet` needs a repair to check (a fallback value is a guess).

The commands run on Linux, with a native frog built by
`OUT=<folder> FROG=<a native frog> bash Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`). `frog check`
writes the repairs into the files, so they run on a copy. From the repository root:

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD
rm -rf /tmp/check-fixes-demo && cp -R Examples/Froglet/check-fixes /tmp/check-fixes-demo && cd /tmp/check-fixes-demo
$FROG check --dry-run --format agent main.flet; echo "exit $?"
```

`--dry-run` prints the repairs and writes nothing; the check is of the file as it is:

<!-- output: dry -->
```
fixed /tmp/check-fixes-demo/main.flet:3 FLET1101 syntax hint.FLET1101.froglet-has-no-a-variable-is
  - let mut count = 0
  + var count = 0
fixed /tmp/check-fixes-demo/main.flet:6 FLET1759 shortcuts.bare-condition hint.FLET1759.bare-conditions-are-denied-here-the
  - if name.length > 3 {
  + if (name.length > 3) {
fixed /tmp/check-fixes-demo/main.flet:10 FLET1214 types hint.FLET1214.froglets-type-of-true-and-false
  - Boolean many = count > 1
  + Bool many = count > 1
fixed /tmp/check-fixes-demo/main.flet:11 FLET1213 lists hint.FLET1213.list-has-no-property-froglets-is
  - print("${names.size} names")
  + print("${names.length} names")
fixed 4 in 1 file (dry run: nothing written)
/tmp/check-fixes-demo/main.flet:3:5 FLET1101 Expected ';' or a line break between statements. Froglet has no 'let mut': a variable is declared with 'var'.
  write: var count = 0
/tmp/check-fixes-demo/main.flet:6:5 FLET1759 Shortcut 'if name.length > 3 {' (shortcuts.bare-condition) is denied by line 3 of project.pad ('syntax.deny = [shortcuts.bare-condition]'). Write 'if (name.length > 3) {' or change the restriction. Bare conditions are denied here: the header goes in parentheses.
  write: if (name.length > 3) {
/tmp/check-fixes-demo/main.flet:10:1 FLET1214 Unknown type 'Boolean'. Froglet's type of true and false is 'Bool'.
  write: Bool many = count > 1
/tmp/check-fixes-demo/main.flet:11:16 FLET1213 Undefined native property 'size'. List has no property 'size'; Froglet's is 'length'.
  write: print("${names.length} names")
error: Compilation failed: 4 error(s)
exit 1
```

```bash
$FROG check main.flet; echo "exit $?"
```

The repairs are written, each printed, and the repaired file checks:

<!-- output: check -->
```
fixed /tmp/check-fixes-demo/main.flet:3 FLET1101 syntax hint.FLET1101.froglet-has-no-a-variable-is
  - let mut count = 0
  + var count = 0
fixed /tmp/check-fixes-demo/main.flet:6 FLET1759 shortcuts.bare-condition hint.FLET1759.bare-conditions-are-denied-here-the
  - if name.length > 3 {
  + if (name.length > 3) {
fixed /tmp/check-fixes-demo/main.flet:10 FLET1214 types hint.FLET1214.froglets-type-of-true-and-false
  - Boolean many = count > 1
  + Bool many = count > 1
fixed /tmp/check-fixes-demo/main.flet:11 FLET1213 lists hint.FLET1213.list-has-no-property-froglets-is
  - print("${names.size} names")
  + print("${names.length} names")
fixed 4 in 1 file
OK main.flet (0 functions, 63 instructions)
exit 0
```

```bash
$FROG run main.flet; echo "exit $?"
```

<!-- output: run -->
```
4 names
3 long names
exit 0
```

```bash
$FROG check --format agent tocheck.flet; echo "exit $?"
```

Nothing is applied: the repair is a hint, and the error is left.

<!-- output: tocheck -->
```
/tmp/check-fixes-demo/tocheck.flet:7:14 FLET1216 Argument for parameter 'name' expects 'String', but received 'String?'. capitals.get("fr") is a 'String?', null when the key is missing; 'name' needs a 'String': give get a fallback, get(key, fallback).
  write: print(banner(capitals.get("fr", "")))
error: Compilation failed: 1 error(s)
exit 1
```

The same from PowerShell on Windows, with a native frog of the branch on the path (not run):

```powershell
Copy-Item -Recurse Examples\Froglet\check-fixes $env:TEMP\check-fixes-demo
Set-Location $env:TEMP\check-fixes-demo
frog check --dry-run --format agent main.flet; "exit $LASTEXITCODE"
frog check main.flet; "exit $LASTEXITCODE"
frog run main.flet
frog check --format agent tocheck.flet; "exit $LASTEXITCODE"
```

## Turning it off, and what is never written

- `frog check --no-fix`: check only, as before 2026-12-18; the repairs stay hints (`write:` lines).
- In `project.pad`: `fix { auto = off }`, or the line `fix auto off`. `frog fix` still repairs.
- In `project.pad`: `fix { skip = [lists] }` (or `fix skip lists`) keeps a category out, of `frog check` and of
  `frog fix` alike; `--skip` and `--only` work on `frog check` too.
- Never written: a file of a library or package with its own `project.pad`, a file under a hidden folder
  (`.frog/packages`) or a build output, a file outside the project, a file that says it is generated (`// Generated
  by ...`, `do not edit`). A read-only file gets its repairs printed as `not applied ...: the file cannot be written`.
- Line ends (`\r\n` or `\n`) and a missing final newline are kept.
- `frog run`, `frog build` and `frog test` write no file: `frog fix` repairs for a workflow that only runs.

`Tools/FrogCliSelfHost/tests/CheckFixes.sh <native frog> <work folder>` runs the commands above on a copy and compares
their output with this file, and checks each case of the list.
