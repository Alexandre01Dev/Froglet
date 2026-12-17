# frog fix: Froglet written with another language's syntax

Three small programs, each written the way a model trained on another language tends to write Froglet:

| File | Dialect | Foreign forms in it |
|---|---|---|
| `rust_dialect.flet` | Rust | `fn`, `-> T`, `i64`, `Vec<T>`, `Option<T>`, `let mut`, `if` without brackets, `match x {` |
| `kotlin_dialect.flet` | Kotlin | a `val` field, `open fun`, an expression body `fun f(): Int = ...`, `val` local, `if (c) { a } else { b }` as an expression |
| `python_dialect.flet` | Python | `def`, `-> int`, `str`, `int`, `bool`, a local `name: int = 0`, `for i in ...` and `if` without brackets, `and`, `or`, `not` |

None of them compiles as written. `frog fix` (the frog written in Froglet, Tools/FrogCliSelfHost) applies the repairs
that are certain, compiles again after each round, keeps a repair only when the judge accepts it, and prints what it
did. Every repair below belongs to the category `syntax` (another language's syntax) or `types` (another language's
names of types); both count as one kind of repair with their own bound of 60 (Fix.flet, `maxSyntaxRepairs`).

All Bash lines below were run on the agents machine (Linux) with a native frog of this branch's head, `frog`, from a
copy of this folder; the outputs are pasted as printed (the folder path shortened to the file names). PowerShell
lines are given for Windows and were not run.

## What `frog check` says (the messages an AI reads)

Each hint carries a `write:` line; the certain ones are what `frog fix` applies.

```
$ frog check --format agent rust_dialect.flet
rust_dialect.flet:1:4 FLET1101 Expected ';' or a line break between statements. Froglet declares a function as 'fun name(a: Type): Type { ... }': 'fun', the types after the names, the return type after ':'.
  write: fun sum_to(n: Int): Int {
rust_dialect.flet:2:9 FLET1101 Expected ';' or a line break between statements. Froglet has no 'let mut': a variable is declared with 'var'.
  write: var total = 0
rust_dialect.flet:9:4 FLET1101 Expected ';' or a line break between statements. Froglet declares a function as 'fun name(a: Type): Type { ... }': 'fun', the types after the names, the return type after ':'.
  write: fun first_long(words: List<String>, min: Int): String? {
rust_dialect.flet:11:12 FLET1103 Expected '(', found a name. An 'if' condition is written in parentheses in Froglet: 'if (condition) { ... }'.
  write: if (w.length >= min) {
rust_dialect.flet:18:4 FLET1101 Expected ';' or a line break between statements. Froglet declares a function as 'fun name(a: Type): Type { ... }': 'fun', the types after the names, the return type after ':'.
  write: fun sign(x: Int): String {
rust_dialect.flet:19:18 FLET1101 Expected ';' or a line break between statements. Froglet's match takes its value in brackets: match (value) { pattern => result, _ => other }.
  write: return match (x > 0) {
error: Compilation failed: 6 error(s)
```
(exit 1)


```
$ frog check --format agent kotlin_dialect.flet
kotlin_dialect.flet:2:5 FLET1106 A class body can contain only fields, a constructor, and methods. A field is declared with 'var', not 'val': var step: Type.
  write: var step: Int
kotlin_dialect.flet:8:5 FLET1106 A class body can contain only fields, a constructor, and methods. Froglet has no 'open': every method can be overridden, with 'override'.
  write: fun next(value: Int): Int {
kotlin_dialect.flet:13:31 FLET1101 Expected ';' or a line break between statements. A function's body is a block in Froglet: fun area(): Int { return w * h }, not '= expression'.
  write: fun area(w: Int, h: Int): Int { return w * h }
kotlin_dialect.flet:16:9 FLET1101 Expected ';' or a line break between statements. Froglet declares a variable with 'var', not 'val'.
  write: var a: Int = if (x < 0) { -x } else { x }
kotlin_dialect.flet:16:34 FLET1103 Expected ':', found '}'. An 'if' expression takes its branches without braces in Froglet: if (c) a else b (braces after the condition are a map).
  write: var a: Int = if (x < 0) -x else x
error: Compilation failed: 5 error(s)
```
(exit 1)


```
$ frog check --format agent python_dialect.flet
python_dialect.flet:1:5 FLET1101 Expected ';' or a line break between statements. Froglet declares a function as 'fun name(a: Type): Type { ... }': 'fun', the types after the names, the return type after ':'.
  write: fun count_vowels(text: String): Int {
python_dialect.flet:2:10 FLET1101 Expected ';' or a line break between statements. A local variable is declared with 'var': var total: Type = value.
  write: var total: int = 0
python_dialect.flet:3:9 FLET1103 Expected '(', found a name. A 'for' header is written in parentheses in Froglet: 'for (x in xs) { ... }'.
  write: for (i in 0..text.length) {
python_dialect.flet:4:10 FLET1101 Expected ';' or a line break between statements. A local variable is declared with 'var': var c: Type = value.
  write: var c: str = text.substring(i, 1)
python_dialect.flet:5:12 FLET1103 Expected '(', found a name. An 'if' condition is written in parentheses in Froglet: 'if (condition) { ... }'.
  write: if (c == "a" || c == "e" || c == "i" || c == "o" || c == "u") {
python_dialect.flet:12:5 FLET1101 Expected ';' or a line break between statements. Froglet declares a function as 'fun name(a: Type): Type { ... }': 'fun', the types after the names, the return type after ':'.
  write: fun both(a: Bool, b: Bool): Bool {
python_dialect.flet:13:14 FLET1101 Expected ';' or a line break between statements.
error: Compilation failed: 7 error(s)
```
(exit 1)


## What `frog fix` repairs, per category

Every repair here is of the category `syntax`, except the two `types` ones of the Python file, which the
compiler can only see once the syntax is repaired (a later round).

```
$ frog fix rust_dialect.flet
fixed rust_dialect.flet:1 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - fn sum_to(n: i64) -> i64 {
  + fun sum_to(n: Int): Int {
fixed rust_dialect.flet:2 FLET1101 syntax hint.FLET1101.froglet-has-no-a-variable-is
  - let mut total = 0
  + var total = 0
fixed rust_dialect.flet:9 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - fn first_long(words: Vec<String>, min: i64) -> Option<String> {
  + fun first_long(words: List<String>, min: Int): String? {
fixed rust_dialect.flet:11 FLET1103 syntax hint.FLET1103.an-condition-is-written-in-parentheses
  - if w.length >= min {
  + if (w.length >= min) {
fixed rust_dialect.flet:18 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - fn sign(x: i64) -> String {
  + fun sign(x: Int): String {
fixed rust_dialect.flet:19 FLET1101 syntax hint.FLET1101.froglets-takes-its-value-in-brackets
  - return match x > 0 {
  + return match (x > 0) {
rust_dialect.flet compiles after 6 repairs.
```
(exit 0)


```
$ frog fix kotlin_dialect.flet
fixed kotlin_dialect.flet:2 FLET1106 syntax hint.FLET1106.a-field-is-declared-with-not
  - val step: Int
  + var step: Int
fixed kotlin_dialect.flet:8 FLET1106 syntax hint.FLET1106.froglet-has-no-every-method-can
  - open fun next(value: Int): Int {
  + fun next(value: Int): Int {
fixed kotlin_dialect.flet:13 FLET1101 syntax hint.FLET1101.a-functions-body-is-a-block
  - fun area(w: Int, h: Int): Int = w * h
  + fun area(w: Int, h: Int): Int { return w * h }
fixed kotlin_dialect.flet:16 FLET1101 syntax hint.FLET1101.froglet-declares-a-variable-with-not
  - val a: Int = if (x < 0) { -x } else { x }
  + var a: Int = if (x < 0) { -x } else { x }
fixed kotlin_dialect.flet:16 FLET1103 syntax hint.FLET1103.an-expression-takes-its-branches-without
  - var a: Int = if (x < 0) { -x } else { x }
  + var a: Int = if (x < 0) -x else x
kotlin_dialect.flet compiles after 5 repairs.
```
(exit 0)


```
$ frog fix python_dialect.flet
fixed python_dialect.flet:1 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - def count_vowels(text: str) -> int {
  + fun count_vowels(text: String): Int {
fixed python_dialect.flet:2 FLET1101 syntax hint.FLET1101.a-local-variable-is-declared-with
  - total: int = 0
  + var total: int = 0
fixed python_dialect.flet:3 FLET1103 syntax hint.FLET1103.a-header-is-written-in-parentheses
  - for i in 0..text.length {
  + for (i in 0..text.length) {
fixed python_dialect.flet:4 FLET1101 syntax hint.FLET1101.a-local-variable-is-declared-with
  - c: str = text.substring(i, 1)
  + var c: str = text.substring(i, 1)
fixed python_dialect.flet:5 FLET1103 syntax hint.FLET1103.an-condition-is-written-in-parentheses
  - if c == "a" or c == "e" or c == "i" or c == "o" or c == "u" {
  + if (c == "a" || c == "e" || c == "i" || c == "o" || c == "u") {
fixed python_dialect.flet:12 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - def both(a: bool, b: bool) -> bool {
  + fun both(a: Bool, b: Bool): Bool {
fixed python_dialect.flet:13 FLET1101 syntax and
  - return a and not b
  + return a && not b
fixed python_dialect.flet:13 FLET1101 syntax hint.FLET1101.froglet-joins-conditions-with-and-and
  - return a && not b
  + return a && !b
fixed python_dialect.flet:2 FLET1214 types hint.FLET1214.froglet-writes-for
  - var total: int = 0
  + var total: Int = 0
fixed python_dialect.flet:4 FLET1214 types hint.FLET1214.froglet-writes-for
  - var c: str = text.substring(i, 1)
  + var c: String = text.substring(i, 1)
python_dialect.flet compiles after 10 repairs.
```
(exit 0)


## The categories, and the rules of `syntax`

```
$ frog fix --list .
frog fix categories for .:
  strings: 102 rules, and hints, core table, on
  lists: 120 rules, and hints, core table, on
  maps: 52 rules, and hints, core table, on
  sets: 23 rules, and hints, core table, on
  numbers: 40 rules, and hints, core table, on
  optionals: 4 rules, and hints, core table, on
  syntax: 60 rules, and hints, core table, on
  types: 24 rules, and hints, core table, on
  names: 0 rules, and hints, core table, on
  markup: 27 rules, and hints, core table, on
  moss: 17 rules, and hints, core table, on
  std.http.responses: 5 rules, bundled library std.http, on
  std.http.requests: 3 rules, bundled library std.http, on
  std.http.servers: 1 rule, bundled library std.http, on
```
(exit 0)


The rules of the table in the category `syntax` (the hand-written hints of this category are not listed: they are
rules of the compiler, named `hint.<code>.<words>`, as in the `fixed` lines above):

```
$ frog fix --list --rules . | sed -n "/^  syntax:/,/^  types:/p"
  syntax: 60 rules, and hints, core table, on
    True
    False
    let
    letmut
    val
    auto
    final
    function
    void
    :void
    and
    or
    not
    ===
    !==
    instanceof
    isinstance()
    typeof s === "string"
    type(
    )==str
    typeof n
    ?:
    p!!.length
    p!.length
    o.unwrap_or("none")
    o.getOrElse { "none" }
    o.orElse("none")
    isNone
    ===undefined
    .is_none()
    .isPresent()
    .is_some()
    toUpperCase
    const
    of
    foreach
    var
    for v in xs { print(v) }
    while n > 5 { n -= 1 }
    if c { print("yes") }
    elif
    elsif
    unless c { print("no") }
    pass
    print()
    new
    getMessage()
    assert n == 7
    assert()
    errors.New()
    class P(val x: Int)
    data class P(val x: Int)
    record P(int x) {}
    struct P { x: i64 }
    self
    public
    override
    class
    defaultfunction
    pubfn
  types: 24 rules, and hints, core table, on
```

## `--skip` and `--only`

With `types` skipped, the syntax is repaired and the two type names are left, with their hint:

```
$ frog fix --dry-run --skip types python_dialect.flet
fixed python_dialect.flet:1 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - def count_vowels(text: str) -> int {
  + fun count_vowels(text: String): Int {
fixed python_dialect.flet:2 FLET1101 syntax hint.FLET1101.a-local-variable-is-declared-with
  - total: int = 0
  + var total: int = 0
fixed python_dialect.flet:3 FLET1103 syntax hint.FLET1103.a-header-is-written-in-parentheses
  - for i in 0..text.length {
  + for (i in 0..text.length) {
fixed python_dialect.flet:4 FLET1101 syntax hint.FLET1101.a-local-variable-is-declared-with
  - c: str = text.substring(i, 1)
  + var c: str = text.substring(i, 1)
fixed python_dialect.flet:5 FLET1103 syntax hint.FLET1103.an-condition-is-written-in-parentheses
  - if c == "a" or c == "e" or c == "i" or c == "o" or c == "u" {
  + if (c == "a" || c == "e" || c == "i" || c == "o" || c == "u") {
fixed python_dialect.flet:12 FLET1101 syntax hint.FLET1101.froglet-declares-a-function-as-the
  - def both(a: bool, b: bool) -> bool {
  + fun both(a: Bool, b: Bool): Bool {
fixed python_dialect.flet:13 FLET1101 syntax and
  - return a and not b
  + return a && not b
fixed python_dialect.flet:13 FLET1101 syntax hint.FLET1101.froglet-joins-conditions-with-and-and
  - return a && not b
  + return a && !b
python_dialect.flet:2:16 FLET1214 Unknown type 'int'. Froglet writes 'Int' for 'int'.
  write: var total: Int = 0
python_dialect.flet:4:16 FLET1214 Unknown type 'str'. Froglet writes 'String' for 'str'.
  write: var c: String = text.substring(i, 1)
python_dialect.flet still fails after 8 repairs (dry run: nothing written): 2 errors left.
```
(exit 1)


With only `types`, nothing is repaired: the first error is a syntax one, and the type names are not reached:

```
$ frog fix --dry-run --only types python_dialect.flet
python_dialect.flet:1:5 FLET1101 Expected ';' or a line break between statements. Froglet declares a function as 'fun name(a: Type): Type { ... }': 'fun', the types after the names, the return type after ':'.
  write: fun count_vowels(text: String): Int {
python_dialect.flet still fails after 0 repairs: 1 error left.
```
(exit 1)


## After `frog fix`: it compiles and runs

`frog run` used the runtime of the checkout (`FROG_REPO_ROOT` set to it).

```
$ frog check rust_dialect.flet
OK rust_dialect.flet (3 functions, 119 instructions)
```
(exit 0)


```
$ frog run rust_dialect.flet
55
frog
not positive
```
(exit 0)


```
$ frog run kotlin_dialect.flet
6
12
7
```
(exit 0)


```
$ frog run python_dialect.flet
2
true
```
(exit 0)


## The same in PowerShell on Windows (not run)

```powershell
Copy-Item Examples\Froglet\fix_foreign_syntax\*.flet $env:TEMP\fixdemo\
Set-Location $env:TEMP\fixdemo
frog check --format agent rust_dialect.flet
frog fix --list .
frog fix --dry-run --skip types python_dialect.flet
frog fix --dry-run --only types python_dialect.flet
frog fix rust_dialect.flet; frog fix kotlin_dialect.flet; frog fix python_dialect.flet
frog run rust_dialect.flet
```

The files of this folder are the ones before `frog fix`: run it on a copy.
