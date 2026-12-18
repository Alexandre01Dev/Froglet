# Shortcuts and their methods

Every shortcut of the core language has a method that gives the same result, and a project can turn the shortcut off
in `project.pad` (FROGLET_SPEC.md §15.1, "Core shortcuts"). Here: `"-" * 20` is the shortcut of `"-".repeat(20)`, and
`padStart` / `padEnd` pad a String to a width (no shortcut). They need the frog written in Froglet
(`Tools/FrogCliSelfHost`); the C# frog does not have them.

The commands run from the repository root on Linux, with a native frog built by
`OUT=<folder> FROG=<a native frog> bash Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`):

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD
cd Examples/Froglet/shortcuts
$FROG run main.flet
```

It prints `expected.txt`:

```
--------------------
--------------------
ababab
ababab
|
007
   right|
left....|
1231231abc
long enough
name     legs
=============
frog.....   4
tadpole..   0
newt.....   4
```

The same output on FletVm and on the web. The FletVm binary is built by the C# frog's C backend, as
`Tools/FletSelfHost/tests/backends/table.sh` does it: `cd Tools/FletVm && FROGLET_CC=<clang -D_GNU_SOURCE wrapper> <C#
frog> build --native main.flet -o /tmp/fletvm`.

```bash
$FROG build --bytecode main.flet -o /tmp/shortcuts.fletbc && FLETVM_FILE=/tmp/shortcuts.fletbc <FletVm binary>
$FROG build --target web main.flet -o /tmp/shortcuts-web && node ../../../Tools/FletSelfHost/tests/shortcuts_web.mjs /tmp/shortcuts-web/shortcuts.js
```

## A project that turns the shortcut off

`denied/project.pad` says `syntax.deny = [shortcuts.repeat]`. The method stays allowed; the shortcut is refused, and the
message names the method to write (`--no-fix`: `frog check` would otherwise write the repair into the example,
Examples/Froglet/check-fixes):

```bash
cd denied && $FROG check --no-fix main.flet
```
```
error FLET1759: Shortcut '"-" * 20' (shortcuts.repeat) is denied by line 3 of project.pad ('syntax.deny = [shortcuts.repeat]'). Write '"-".repeat(20)' or change the restriction.
  --> .../Examples/Froglet/shortcuts/denied/main.flet:3:7
```

`syntax.deny = [shortcuts]` turns off every core shortcut that has a name: `shortcuts.repeat` (`s * n`),
`shortcuts.slice` (`xs[a:b]` and the other slices), `shortcuts.range` (`a..b` in a `for`).

## The check

```bash
Tools/FletSelfHost/tests/shortcuts.sh <folder>/frog-next /tmp/shortcuts-check <FletVm binary>
```

It runs the program on the three backends, checks the denied project, and denies the whole family in a scratch project.
