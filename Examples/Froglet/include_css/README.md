# include_css: a screen and its plain CSS file, checked by the frog written in Froglet

`app.css` is an ordinary CSS file, served as written: nothing in it is Froglet. `good.fletx` includes it with
`include "app.css" as css;` and uses its classes; `wrong.fletx` names a class, a variant and an option that `app.css`
does not have. The frog written in Froglet (Tools/FrogCliSelfHost) reads the selectors of the file
(Tools/FletSelfHost/Css) and gives the screen one member per class:

- `.card` alone on an element: `css.card`, a `Style` (std.ui), as a MOSS style is;
- `.strong` only ever beside `.badge`: a yes/no variant, `css.badge(strong: true)`;
- `.badge[data-tone="green"]` and `[data-tone="amber"]`: a choice, `css.badge(tone: BadgeTone.green)`; without
  `tone`, no attribute.

The value of `css.badge(strong: true, tone: BadgeTone.green)` is the Style `badge strong data-tone=green`: the class
names as `app.css` writes them, and the attribute an element needs. The web writer emits `class="badge strong"`
and `data-tone="green"` separately. Changing a reactive choice updates the attribute; removing the choice clears it.

## Commands

```
frog check Examples/Froglet/include_css/good.fletx
frog build --target web Examples/Froglet/include_css/good.fletx -o out
frog check Examples/Froglet/include_css/wrong.fletx
frog check --format agent Examples/Froglet/include_css/wrong.fletx
frog check --format agent-line Examples/Froglet/include_css/wrong.fletx
```

Serve `out/` over HTTP and open `good.html`. The page loads a copy of `app.css` named `good.css`.
The writer preserves the CSS bytes. Supply any files referenced by relative URLs beside the generated sheet.

## Reproducing the original diagnostics

The original checks below ran on Linux (2026-12-17) through the Froglet CLI's `runCli`, hosted on the C# frog's IL tier, as
`Tools/FrogCliSelfHost/tests/Css.sh` runs it. The CLI's sources were assembled into `<src>` as Css.sh does (the
`assemble.ps1` layout, plus the `capability env` and `capability fs` lines in `<src>/project.pad`), then:

```
cat > <src>/readme_boot.flet <<'EOF'
import Cli.Commands.{runCli};
print("=== check good"); print("exit ${runCli(["check", "Examples/Froglet/include_css/good.fletx"])}");
print("=== check wrong"); print("exit ${runCli(["check", "Examples/Froglet/include_css/wrong.fletx"])}");
print("=== agent"); print("exit ${runCli(["check", "--format", "agent", "Examples/Froglet/include_css/wrong.fletx"])}");
print("=== agent-line"); print("exit ${runCli(["check", "--format", "agent-line", "Examples/Froglet/include_css/wrong.fletx"])}");
EOF
cd <src> && FROG_CWD=<repository root> <C# frog> run --il readme_boot.flet
```

The same in PowerShell (not run):

```
pwsh Tools/FrogCliSelfHost/assemble.ps1
$src = "Tools/FrogCliSelfHost/build/src"
# Add to $src/project.pad, after the `capability process` line, as Css.sh does:
#     capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR
#     capability fs "/"
@'
import Cli.Commands.{runCli};
print("=== check good"); print("exit ${runCli(["check", "Examples/Froglet/include_css/good.fletx"])}");
print("=== check wrong"); print("exit ${runCli(["check", "Examples/Froglet/include_css/wrong.fletx"])}");
print("=== agent"); print("exit ${runCli(["check", "--format", "agent", "Examples/Froglet/include_css/wrong.fletx"])}");
print("=== agent-line"); print("exit ${runCli(["check", "--format", "agent-line", "Examples/Froglet/include_css/wrong.fletx"])}");
'@ | Set-Content -Encoding utf8 "$src/readme_boot.flet"
$env:FROG_CWD = (Get-Location).Path
Push-Location $src; & ../../../FrogCli/bin/Debug/net10.0/frog.exe run --il readme_boot.flet; Pop-Location
```

## Output

The lines below are the real output of that run. `exit` is what `runCli` returned (the exit code of `frog`).

`frog check Examples/Froglet/include_css/good.fletx`:

```
OK good.fletx (123 functions, 3029 instructions)
exit 0
```

`frog check Examples/Froglet/include_css/wrong.fletx`: one error per mistake, at the wrong name, naming `app.css` and
its nearest names; a `write:` line, to check, where exactly one name is at an edit distance of 1 (`crad`, `gren`).
`css` and `BadgeTone` exist, so nothing says they are undefined.

```
error FLET1343: `css.crad`: app.css has no class that gives the member `crad`.
  --> Examples/Froglet/include_css/wrong.fletx:5:28
  |
5 |     return <div class={css.crad}>
  |                            ^^^^
  = help: the nearest classes of app.css: `css.card` (.card), `css.badge` (.badge).
  = write: return <div class={css.card}>

error FLET1344: `css.badge` has no parameter `bold`: the class .badge of app.css has no variant or choice that gives it.
  --> Examples/Froglet/include_css/wrong.fletx:6:32
  |
6 |         <span class={css.badge(bold: true)}>Plain</span>
  |                                ^^^^
  = help: `css.badge` takes `tone: BadgeTone` ([data-tone]), `strong: Bool` (.strong).

error FLET1345: `BadgeTone` has no option `gren`: the choice [data-tone] of the class .badge takes "green", "amber".
  --> Examples/Froglet/include_css/wrong.fletx:7:48
  |
7 |         <span class={css.badge(tone: BadgeTone.gren)}>Ready</span>
  |                                                ^^^^
  = help: the nearest options: `BadgeTone.green`, `BadgeTone.amber`.
  = write: <span class={css.badge(tone: BadgeTone.green)}>Ready</span>

error: Compilation failed: 3 error(s)
exit 1
```

`frog check --format agent Examples/Froglet/include_css/wrong.fletx`:

```
Examples/Froglet/include_css/wrong.fletx:5:28 FLET1343 `css.crad`: app.css has no class that gives the member `crad`. the nearest classes of app.css: `css.card` (.card), `css.badge` (.badge).
  write: return <div class={css.card}>
Examples/Froglet/include_css/wrong.fletx:6:32 FLET1344 `css.badge` has no parameter `bold`: the class .badge of app.css has no variant or choice that gives it. `css.badge` takes `tone: BadgeTone` ([data-tone]), `strong: Bool` (.strong).
Examples/Froglet/include_css/wrong.fletx:7:48 FLET1345 `BadgeTone` has no option `gren`: the choice [data-tone] of the class .badge takes "green", "amber". the nearest options: `BadgeTone.green`, `BadgeTone.amber`.
  write: <span class={css.badge(tone: BadgeTone.green)}>Ready</span>
error: Compilation failed: 3 error(s)
exit 1
```

`frog check --format agent-line Examples/Froglet/include_css/wrong.fletx` (each line has its hint, so no `line:`):

```
Examples/Froglet/include_css/wrong.fletx:5:28 FLET1343 `css.crad`: app.css has no class that gives the member `crad`. the nearest classes of app.css: `css.card` (.card), `css.badge` (.badge).
  write: return <div class={css.card}>
Examples/Froglet/include_css/wrong.fletx:6:32 FLET1344 `css.badge` has no parameter `bold`: the class .badge of app.css has no variant or choice that gives it. `css.badge` takes `tone: BadgeTone` ([data-tone]), `strong: Bool` (.strong).
Examples/Froglet/include_css/wrong.fletx:7:48 FLET1345 `BadgeTone` has no option `gren`: the choice [data-tone] of the class .badge takes "green", "amber". the nearest options: `BadgeTone.green`, `BadgeTone.amber`.
  write: <span class={css.badge(tone: BadgeTone.green)}>Ready</span>
error: Compilation failed: 3 error(s)
exit 1
```
