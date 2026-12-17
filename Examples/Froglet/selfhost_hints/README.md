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

## Round 3: suspend fun, val/let with a type, import math.X, a bare field, extends an interface, fields without this., var

Eight more folders, each with one shape that a weak model wrote and no rule recognised: `flet1101-suspend`
(`suspend fun`), `flet1101-val` (`val have: Int = ...`), `flet1302-math` (`import math.PI`), `flet1106-field`
(`age: Int` in a class body), `flet1422` (`class Circle extends Shape` where Shape is an interface), `flet1202-field`
(a field read without `this.`, after FLET1405), `flet1202-var` (a first assignment without `var`), and `check-one-run`
(three constructs in one file). Same command:

```bash
Tools/FletSelfHost/tests/q3_messages.sh --cases Examples/Froglet/selfhost_hints --out /tmp/selfhost_hints
cat /tmp/selfhost_hints/flet1101-suspend.txt /tmp/selfhost_hints/check-one-run.txt   # and the others
```

What it prints (real output):

```
candidate.flet:1:9 FLET1101 Expected ';' or a line break between statements. Froglet writes Kotlin's 'suspend fun' as 'async fun': a caller gets a Future and writes 'await f(x)', and delay(100) is 'await sleep(100ms)'.
  write: async fun fetchUser(id: String): Int {
error: Compilation failed: 1 error(s)
candidate.flet:2:9 FLET1101 Expected ';' or a line break between statements. Froglet declares a variable with 'var', not 'val'.
  write: var have: Int = stock.get(item) ?? 0
error: Compilation failed: 1 error(s)
candidate.flet:1:1 FLET1302 Unable to read imported module 'math.flet'. 'PI' is in std.math: import from there by name, and the uses stay as they are.
  write: import std.math.{PI}
candidate.flet:2:1 FLET1302 Unable to read imported module 'math.flet'. 'sqrt' is in std.math: import from there by name, and the uses stay as they are.
  write: import std.math.{sqrt}
error: Compilation failed: 2 error(s)
candidate.flet:7:5 FLET1106 A class body can contain only fields, a constructor, and methods. A field is declared with 'var': var age: Type.
  write: var age: Int
error: Compilation failed: 1 error(s)
candidate.flet:4:22 FLET1422 Type 'Shape' is an interface and cannot be extended as a class. 'Shape' is an interface: a class implements it after ':', class Name : Shape { ... }; 'extends' takes a class.
  write: class Circle : Shape {
error: Compilation failed: 1 error(s)
candidate.flet:2:31 FLET1405 Class field defaults must be literals or empty collection expressions. A typed collection field starts empty by itself: declare it without a value. Methods reach it as this.items.
  write: var items: List<String>
candidate.flet:5:9 FLET1202 Undefined name 'items'. 'items' is a field of Inventory: a method reaches it as this.items.
  write: this.items.add(name)
error: Compilation failed: 2 error(s)
candidate.flet:2:5 FLET1202 Undefined name 'result'. 'result' is assigned here before it is declared: Froglet declares a variable with 'var' at its first assignment.
  write: var result = List<Int>()
error: Compilation failed: 1 error(s)
candidate.flet:3:9 FLET1101 Expected ';' or a line break between statements. Froglet writes Kotlin's 'suspend fun' as 'async fun': a caller gets a Future and writes 'await f(x)', and delay(100) is 'await sleep(100ms)'.
  write: async fun load(id: String): Int {
candidate.flet:8:5 FLET1106 A class body can contain only fields, a constructor, and methods. A field is declared with 'var': var radius: Type.
  write: var radius: Float
candidate.flet:1:1 FLET1302 Unable to read imported module 'math.flet'. 'PI' is in std.math: import from there by name, and the uses stay as they are.
  write: import std.math.{PI}
error: Compilation failed: 3 error(s)
```

Every `write:` above is certain: `frog fix` applies them. `check-one-run` holds three foreign constructs; a parse error
hides the checker's errors, so `frog check --format agent` applies the certain writes in memory (as
`frog fix --dry-run`), compiles again, and prints what that uncovers, with the original file's line numbers: one run
names all three. `--format agent-line` is the same, plus `  line: <source line>` under a diagnostic with no hint.
