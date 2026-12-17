# Hints of the Froglet-written compiler: FLET1214, FLET1202, FLET1302, FLET1106, FLET1405

One failing program per code, `<code>/failing.flet`, each written with a habit of another language. The
Froglet-written `frog check --format agent` (Tools/FrogCliSelfHost, compiler in Tools/FletSelfHost) prints the
diagnostic, then a sentence saying what Froglet wants, then, when one line can be right, `write:` and that line.
The C# `frog check` prints today's messages only.

## Run them

On a Linux machine, from the repository root, with the C# frog built once (`dotnet build Tools/FrogCli -c Debug`).
The Froglet-written `frog` runs hosted on the C# `frog run --il` (two to three minutes, most of it compiling the
compiler):

```bash
Tools/FletSelfHost/tests/q3_messages.sh --cases Examples/Froglet/selfhost_hints --out /tmp/selfhost_hints
cat /tmp/selfhost_hints/flet1214.txt /tmp/selfhost_hints/flet1202.txt /tmp/selfhost_hints/flet1302.txt \
    /tmp/selfhost_hints/flet1106.txt /tmp/selfhost_hints/flet1405.txt
```

(Each file is copied as `candidate.flet`, so that is the name the output gives.)

## What it prints

```
candidate.flet:2:14 FLET1214 Unknown type 'Integer'. Froglet writes 'Int' for 'Integer'.
  write: fun twice(x: Int): Int {
error: Compilation failed: 1 error(s)
candidate.flet:2:1 FLET1202 Undefined name 'System'. Froglet prints a line with print(...).
  write: print("hello")
error: Compilation failed: 1 error(s)
candidate.flet:2:1 FLET1302 Unable to read imported module 'std/channels.flet'. 'Channel' is in std.sync.
  write: import std.sync.{Channel};
error: Compilation failed: 1 error(s)
candidate.flet:4:5 FLET1106 A class body can contain only fields, a constructor, and methods. Froglet's constructor is 'init(...)', its parameters written 'name: Type'.
  write: init(x: Int) {
error: Compilation failed: 1 error(s)
candidate.flet:4:26 FLET1405 Class field defaults must be literals or empty collection expressions. Declare 'var engine: Engine' and set 'this.engine = Engine()' in init.
error: Compilation failed: 1 error(s)
```

The C# `frog check` reports 4, 3, 1, 9 and 2 errors for these five files (19); the Froglet-written one prints 5, one
per file: the others follow from the one shown (the second `Integer` and the uses of `twice`; `out` and `println` on
`System`; the parse errors after the Java constructor; FLET1433 for the field left without a value). The first four
`write:` lines are certain: `frog fix` applies them, and the programs then print `8`, `hello`, `ok` and `3`. FLET1405
has no `write:` (two lines are needed).
