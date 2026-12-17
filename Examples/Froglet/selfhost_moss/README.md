# selfhost_moss: `frog check` of a screen and its MOSS style, by the frog written in Froglet

`app.moss` is the style; `good.fletx` uses it right, `wrong.fletx` names a style, a variant and an option that
`app.moss` does not have. The frog written in Froglet (Tools/FrogCliSelfHost) compiles the `.moss` file with MOSS
ported to Froglet (Tools/FletSelfHost/Moss), so a wrong name is an error at its place, with the nearest names
`app.moss` accepts. It checks the screen; it does not build it into a page yet (no page writer).

## Commands

```
frog check Examples/Froglet/selfhost_moss/good.fletx
frog check Examples/Froglet/selfhost_moss/wrong.fletx
frog check --format agent Examples/Froglet/selfhost_moss/wrong.fletx
```

`frog` here is the frog written in Froglet. The output below is real: it was produced on 2026-12-17 by that frog's
`runCli(["check", ...])`, run hosted on the C# frog's IL tier the way `Tools/FrogCliSelfHost/tests/FirstUse.sh`
runs it (sources assembled as `Tools/FrogCliSelfHost/assemble.ps1` does, then `frog run --il` of a program calling
`Cli.Commands.runCli`). A native build of the self-hosted frog was not made for it.

## Output

`good.fletx`, exit 0:

```
OK good.fletx (124 functions, 3064 instructions)
```

`wrong.fletx`, exit 1 (the source lines and carets are left out here):

```
error FLET1922: The type of an attribute is not known here: an attribute takes a String, an Int, a Float, a Bool, a Style or a String?. Give the value a type.
  --> Examples/Froglet/selfhost_moss/wrong.fletx:6:24
error FLET1202: Undefined name 's'.
  --> Examples/Froglet/selfhost_moss/wrong.fletx:6:24
  = help: app.moss has no style `crad`; the nearest: `s.card`, `s.badge`, `s.tokens`.
error FLET1213: Undefined native property 'crad'.
  --> Examples/Froglet/selfhost_moss/wrong.fletx:6:26
  = help: app.moss has no style `crad`; the nearest: `s.card`, `s.badge`, `s.tokens`.
error FLET1290: Function 's.badge' has no parameter named 'bold'.
  --> Examples/Froglet/selfhost_moss/wrong.fletx:7:30
  = help: `s.badge` takes `tone: BadgeTone`, `strong: Bool`.
error FLET1202: Undefined name 'BadgeTone'.
  --> Examples/Froglet/selfhost_moss/wrong.fletx:8:36
  = help: `BadgeTone` has no option `gren`; the nearest: `BadgeTone.green`, `BadgeTone.plain`, `BadgeTone.amber`.
error FLET1213: Undefined native property 'gren'.
  --> Examples/Froglet/selfhost_moss/wrong.fletx:8:46
  = help: `BadgeTone` has no option `gren`; the nearest: `BadgeTone.green`, `BadgeTone.plain`, `BadgeTone.amber`.
error: Compilation failed: 6 error(s)
```

`--format agent`, one line per error:

```
Examples/Froglet/selfhost_moss/wrong.fletx:6:24 FLET1922 The type of an attribute is not known here: an attribute takes a String, an Int, a Float, a Bool, a Style or a String?. Give the value a type.
Examples/Froglet/selfhost_moss/wrong.fletx:6:24 FLET1202 Undefined name 's'. app.moss has no style `crad`; the nearest: `s.card`, `s.badge`, `s.tokens`.
Examples/Froglet/selfhost_moss/wrong.fletx:6:26 FLET1213 Undefined native property 'crad'. app.moss has no style `crad`; the nearest: `s.card`, `s.badge`, `s.tokens`.
Examples/Froglet/selfhost_moss/wrong.fletx:7:30 FLET1290 Function 's.badge' has no parameter named 'bold'. `s.badge` takes `tone: BadgeTone`, `strong: Bool`.
Examples/Froglet/selfhost_moss/wrong.fletx:8:36 FLET1202 Undefined name 'BadgeTone'. `BadgeTone` has no option `gren`; the nearest: `BadgeTone.green`, `BadgeTone.plain`, `BadgeTone.amber`.
Examples/Froglet/selfhost_moss/wrong.fletx:8:46 FLET1213 Undefined native property 'gren'. `BadgeTone` has no option `gren`; the nearest: `BadgeTone.green`, `BadgeTone.plain`, `BadgeTone.amber`.
error: Compilation failed: 6 error(s)
```

The frog prints the file's full path; it is shortened to the repository path above. The codes, places and messages
are the ones the C# frog with MOSS gives for the same mistakes in a `.flet` file (the C# `frog check` does not take a
`.fletx`; FLET1922 is the screen's attribute check). The `= help:` lines come from
`Tools/FletSelfHost/Diagnostics/MossHints.flet`; the C# frog does not print them.
