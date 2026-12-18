# selfhost_screen_checks: screen mistakes that `frog check` and `frog fix` catch, by the frog written in Froglet

`wrong.fletx` is a screen holding the three mistakes that the released tools build with no message and that give a
page which cannot work, and three habits of other languages:

- `fun App(): Node` without `export` (FLET1936): the released `frog build --target web` ends with exit 0 and writes no
  page;
- markup written as a statement with no `return` (`Title`, FLET1937): the component returns nothing and the page
  throws FLET2006 when it opens;
- `return` alone on its line, the markup on the next one (`Note`, FLET1217): the help now says to start the markup on
  the line of `return`, and the `write:` line joins the two lines;
- `text.toUpperCase()` (FLET1213), `open ? "Hide" : "Show"` (FLET1103), `names = names + ["frog"]` (FLET1224).

`fixed.fletx` is what `frog fix` writes for it (the file comment aside). Every repair above is certain, so `frog fix`
applies them all. The rules and their levels are in `HANDOVER-p3-screen-checks.md` at the repository root. Since
2026-12-18 `frog check` applies them itself (Examples/Froglet/check-fixes): the first two checks below use `--no-fix`
to show the mistakes and leave the file as it is.

## Commands (Linux)

```
frog check --no-fix Examples/Froglet/selfhost_screen_checks/wrong.fletx
frog check --no-fix --format agent Examples/Froglet/selfhost_screen_checks/wrong.fletx
frog build --target web Examples/Froglet/selfhost_screen_checks/wrong.fletx -o /tmp/screen-out
frog fix --dry-run Examples/Froglet/selfhost_screen_checks/wrong.fletx
frog fix Examples/Froglet/selfhost_screen_checks/wrong.fletx
frog check Examples/Froglet/selfhost_screen_checks/wrong.fletx
frog explain FLET1936
frog explain FLET1937
```

`frog` here is the frog written in Froglet (Tools/FrogCliSelfHost). The outputs below are real: they were produced on
2026-12-17 on the agents machine by that frog's `runCli([...])` with these arguments, run hosted on the C# frog's IL
tier as `Tools/FrogCliSelfHost/tests/Fix.sh` runs it (sources assembled as `Tools/FrogCliSelfHost/assemble.ps1` does,
then `frog run --il` of a program calling `Cli.Commands.runCli`), on a copy of this folder. The frog prints full paths;
they are shortened to the repository path here. No native build of the self-hosted frog was made for it.

## PowerShell (not run)

The same commands from PowerShell, with a native build of the self-hosted frog on the path; they were not run:

```powershell
frog check --no-fix Examples\Froglet\selfhost_screen_checks\wrong.fletx
frog check --no-fix --format agent Examples\Froglet\selfhost_screen_checks\wrong.fletx
frog build --target web Examples\Froglet\selfhost_screen_checks\wrong.fletx -o $env:TEMP\screen-out
frog fix --dry-run Examples\Froglet\selfhost_screen_checks\wrong.fletx
frog fix Examples\Froglet\selfhost_screen_checks\wrong.fletx
frog check Examples\Froglet\selfhost_screen_checks\wrong.fletx
frog explain FLET1936
frog explain FLET1937
```

## Output

`frog check` (human format), exit 1. A parse error stops the compiler before it checks types, so the human format
shows the first one:

```
error FLET1103: Expected CloseParenthesisToken, found StringToken.
  --> Examples/Froglet/selfhost_screen_checks/wrong.fletx:11:29
   |
11 |     <p class="note">{open ? "Hide" : "Show"}</p>;
   |                             ^^^^^^
  = help: Froglet has no '?:' operator: 'if' is an expression, if (condition) a else b.
  = write: <p class="note">{if (open) "Hide" else "Show"}</p>;

error: Compilation failed: 1 error(s)
```

`frog check --format agent`, exit 1. One run reports what the certain repairs, applied in memory, let the compiler
reach (HANDOVER-p3-messages-3.md, task 3), one line per mistake:

```
Examples/Froglet/selfhost_screen_checks/wrong.fletx:11:29 FLET1103 Expected ')', found a string. Froglet has no '?:' operator: 'if' is an expression, if (condition) a else b.
  write: <p class="note">{if (open) "Hide" else "Show"}</p>;
Examples/Froglet/selfhost_screen_checks/wrong.fletx:6:5 FLET1937 This markup is built and not returned: its value is thrown away. The function returns its markup: write 'return' before the '<'.
  write: return <h1>{text.toUpperCase()}</h1>;
Examples/Froglet/selfhost_screen_checks/wrong.fletx:6:15 FLET1213 Undefined native method 'toUpperCase'. String has no method 'toUpperCase'; Froglet's is 'toUpper()'.
  write: <h1>{text.toUpper()}</h1>;
Examples/Froglet/selfhost_screen_checks/wrong.fletx:10:5 FLET1217 Function '$lambda:122' returns 'Node', but this expression is 'Null'. A line break after 'return' ends it, so the markup below is not returned: start the markup on the line of 'return'.
  write: return <p class="note">{if (open) "Hide" else "Show"}</p>;
Examples/Froglet/selfhost_screen_checks/wrong.fletx:14:1 FLET1936 This screen's 'App' is not exported, so the build writes no page. A screen's App must be exported: the page is built from the exported App.
  write: export fun App(): Node {
Examples/Froglet/selfhost_screen_checks/wrong.fletx:19:64 FLET1224 Operator '+' requires two numbers or two Strings, but found 'List<String>' and 'List<String>'. Froglet's '+' does not join lists: copy the list with xs[:], add each item with add(), then assign the copy.
  write: <button onClick={fun(e: Event) { open = !open; var next = names[:]; next.add("frog"); names = next; }}>Add</button>
error: Compilation failed: 6 error(s)
```

`frog build --target web`, exit 1: the screen is checked before anything is built, so the same errors stop the build
(a screen that compiles is then refused, because this frog has no page writer yet):

```
error FLET1103: Expected CloseParenthesisToken, found StringToken.
  --> Examples/Froglet/selfhost_screen_checks/wrong.fletx:11:29
   |
11 |     <p class="note">{open ? "Hide" : "Show"}</p>;
   |                             ^^^^^^
  = help: Froglet has no '?:' operator: 'if' is an expression, if (condition) a else b.
  = write: <p class="note">{if (open) "Hide" else "Show"}</p>;
error: Compilation failed: 1 error(s)
```

`frog fix --dry-run`, exit 0, nothing written:

```
fixed Examples/Froglet/selfhost_screen_checks/wrong.fletx:11 FLET1103
  - <p class="note">{open ? "Hide" : "Show"}</p>;
  + <p class="note">{if (open) "Hide" else "Show"}</p>;
fixed Examples/Froglet/selfhost_screen_checks/wrong.fletx:6 FLET1937
  - <h1>{text.toUpperCase()}</h1>;
  + return <h1>{text.toUpperCase()}</h1>;
fixed Examples/Froglet/selfhost_screen_checks/wrong.fletx:10 FLET1217
  - return
  + return <p class="note">{if (open) "Hide" else "Show"}</p>;
fixed Examples/Froglet/selfhost_screen_checks/wrong.fletx:14 FLET1936
  - fun App(): Node {
  + export fun App(): Node {
fixed Examples/Froglet/selfhost_screen_checks/wrong.fletx:19 FLET1224
  - <button onClick={fun(e: Event) { open = !open; names = names + ["frog"]; }}>Add</button>
  + <button onClick={fun(e: Event) { open = !open; var next = names[:]; next.add("frog"); names = next; }}>Add</button>
fixed Examples/Froglet/selfhost_screen_checks/wrong.fletx:6 FLET1213
  - return <h1>{text.toUpperCase()}</h1>;
  + return <h1>{text.toUpper()}</h1>;
Examples/Froglet/selfhost_screen_checks/wrong.fletx compiles after 6 repairs (dry run: nothing written).
```

`frog fix`, exit 0: the same lines, the last one `... compiles after 6 repairs.`, and the file is written. Then
`frog check`, exit 0:

```
OK wrong.fletx (128 functions, 3122 instructions)
```

`frog explain FLET1936` and `frog explain FLET1937`, exit 0:

```
FLET1936: A screen's App is not exported.
A screen (a .fletx file) is built into a page from its exported App: `fun App(): Node` without `export` compiles, and the build writes no page. Write `export fun App(): Node {`. A file with no App (components that other screens include) is not concerned. `frog fix` adds the `export`.
FLET1937: Markup built and not returned.
Markup is a value, like a call: written as a statement, it is built and thrown away, and a component whose last statement it is returns nothing (the page then fails with FLET2006 when it opens). Put `return` before the `<`: `return <div>...</div>;`. `frog fix` does it when the markup is the last statement of a function returning Node with no `return`; elsewhere it shows the line to check. `return` alone on its line, the markup below it, is FLET1217: start the markup on the line of `return`.
```
