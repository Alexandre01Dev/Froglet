# Bare conditions: `if c {` without parentheses

The condition of `if`, `else if` and `while`, and the header of `for ... in`, may be written without its parentheses
when a block follows (FROGLET_SPEC.md §9; the shortcut `shortcuts.bare-condition` of §15.1, "Core shortcuts"). Both
forms read to the same program. The first `{` outside parentheses and brackets ends the condition, as in Rust: a map
literal there needs the parenthesized form (`if (m == {}) {`). A project can turn the bare form off, and `frog fix`
then writes the parentheses. This needs the frog written in Froglet (`Tools/FrogCliSelfHost`); the C# frog requires the
parentheses.

The commands run from the repository root on Linux, with a native frog built by
`OUT=<folder> FROG=<a native frog> bash Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`):

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD
cd Examples/Froglet/bare-conditions
$FROG run main.flet
```

It prints `expected.txt`:

```
positive
negative
zero
3 2 1 go
frog
newt
toad
0 4 8
frog 4
snake 0
a wet pond
a toad
same
```

The same output on FletVm and on the web:

```bash
$FROG build --bytecode main.flet -o /tmp/bare.fletbc && FLETVM_FILE=/tmp/bare.fletbc <FletVm binary>
$FROG build --target web main.flet -o /tmp/bare-web && node ../../../Tools/FletSelfHost/tests/shortcuts_web.mjs /tmp/bare-web/bare_conditions.js
```

## A project that turns the form off

`denied/project.pad` says `syntax.deny = [shortcuts.bare-condition]` (`syntax.deny = [shortcuts]` turns it off too,
with the other core shortcuts). Each bare header is FLET1759, naming the form to write (`--no-fix`: `frog check` would
otherwise write the repairs into the example, Examples/Froglet/check-fixes):

```bash
cd denied && $FROG check --no-fix main.flet
```
```
error FLET1759: Shortcut 'if n > 0 {' (shortcuts.bare-condition) is denied by line 3 of project.pad ('syntax.deny = [shortcuts.bare-condition]'). Write 'if (n > 0) {' or change the restriction.
  --> .../denied/main.flet:4:5
  |
4 |     if n > 0 {
  |     ^^^^^^^^
  = help: Bare conditions are denied here: the header goes in parentheses.
  = write: if (n > 0) {
```

and three more (`} else if n < 0 {`, `while countdown > 0 {`, `for i in 0..3 {`). `frog fix` follows the project: it
writes the parentheses, and the file compiles (run it on a copy to keep the example as it is):

```bash
cp -R denied /tmp/bare-denied && cd /tmp/bare-denied && $FROG fix main.flet
```
```
fixed main.flet:4 FLET1759 shortcuts.bare-condition hint.FLET1759.bare-conditions-are-denied-here-the
  - if n > 0 {
  + if (n > 0) {
fixed main.flet:6 FLET1759 shortcuts.bare-condition hint.FLET1759.bare-conditions-are-denied-here-the
  - } else if n < 0 {
  + } else if (n < 0) {
fixed main.flet:13 FLET1759 shortcuts.bare-condition hint.FLET1759.bare-conditions-are-denied-here-the
  - while countdown > 0 {
  + while (countdown > 0) {
fixed main.flet:17 FLET1759 shortcuts.bare-condition hint.FLET1759.bare-conditions-are-denied-here-the
  - for i in 0..3 {
  + for (i in 0..3) {
main.flet compiles after 4 repairs.
```

In a project that denies nothing, the bare form compiles and `frog fix` leaves the file as it is. The category is
`shortcuts` (`frog fix --list`), each repair named after its deny name; `frog fix --skip shortcuts` keeps them out.
The other denied shortcuts are repaired the same way where the method gives the same result: `s * n` to
`s.repeat(n)`, `xs[:]` on a List to `xs.clone()`, `a..b step s` in a `for` to `range(a, b, s)`; the other slices are
printed to check, not applied.

## The check

```bash
Tools/FletSelfHost/tests/bare_conditions.sh <folder>/frog-next /tmp/bare-check <FletVm binary>
```

It runs the program on the three backends, checks the denied project's messages, fixes a copy of it and runs the
result, and checks that `frog fix` leaves this folder's `main.flet` unchanged.
