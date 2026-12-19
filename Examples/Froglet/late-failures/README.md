# Late failures refused when compiling

Some programs compiled and then failed whenever they ran, on every backend and whatever their values: a String's
slice, `substring` given the end where it takes a length, a String joined with `+` to a `var` that only ever holds a
number (a local, a global of the file or one a lambda captures), a Set read by position, a division by the literal 0, an index assignment on a String. The compiler written in
Froglet (`Tools/FletSelfHost`) now refuses them, with the code the run would have ended with, and names the form that
works (step P3.1 of the AI-first plan, `HANDOVER-late-failures.md`; the last two, `HANDOVER-gaps-after-p3.md`). The C#
frog, frozen, still compiles them.

`main.flet` holds the forms that work; `refused/main.flet` the eight that are refused. The commands run from the
repository root on Linux, with a native frog built by `OUT=<folder> FROG=<a native frog> bash
Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`):

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD
cd Examples/Froglet/late-failures
$FROG run main.flet
```

It prints `expected.txt`, as `frog build --bytecode` on FletVm and `frog build --target web` do:

```
ro
rog
count: 6
true
3 0
Frog
visits: 1 calls: 2
```

## The refused forms

`--no-fix`: `frog check` would otherwise write the two certain repairs into the example (Examples/Froglet/check-fixes).

```bash
cd refused && $FROG check --no-fix main.flet
```
```
error FLET2503: Type 'String' does not support slicing: a slice takes a List, and this one fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:4:12
  |
4 |     return word[1:3];
  |            ^^^^^^^^^
  = help: A String's characters are taken with substring(start, length): word.substring(1, 2).
  = write: return word.substring(1, 2);

error FLET3002: substring takes a start and a length, not an end: 'word.substring(1, word.length)' reaches past the end of word and fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:8:12
  |
8 |     return word.substring(1, word.length);
  |            ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
  = help: From 1 to the end is word.substring(1).
  = write: return word.substring(1);

error FLET1224: Operator '+' requires two numbers or two Strings, but found 'String' and 'Number': the var count never holds a String, so this fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:16:12
   |
16 |     return "count: " + count;
   |            ^^^^^^^^^^^^^^^^^
  = help: Froglet's '+' joins two Strings only: write the text as one string, with each value in "${...}".
  = write: return "count: ${count}";

error FLET2503: Type 'Set' does not support indexing: a Set has no positions, and this index fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:20:12
   |
20 |     return seen[0];
   |            ^^^^^^^
  = help: Ask a Set with contains(x), go through it with for (x in s), or keep the values in a List to read them by position.

error FLET2002: Division by zero: Division by the literal 0 fails whenever the program runs, for an Int and a Float alike.
  --> .../Examples/Froglet/late-failures/refused/main.flet:24:20
   |
24 |     return total / 0;
   |                    ^
  = help: Divide by a value that is not 0; when the divisor comes from data, test it first: if (d != 0) { ... }.

error FLET2503: Type 'String' does not support indexed assignment: a String cannot change, and this assignment fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:29:5
   |
29 |     loud[0] = "F";
   |     ^^^^^^^^^^^^^
  = help: A String cannot change: build a new one from its parts, s = s.substring(0, i) + c + s.substring(i + 1).
  = write: loud = "F" + loud.substring(1);

error FLET1224: Operator '+' requires two numbers or two Strings, but found 'String' and 'Int': the var visits never holds a String, so this fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:37:12
   |
37 |     return "visits: " + visits;
   |            ^^^^^^^^^^^^^^^^^^^
  = help: Froglet's '+' joins two Strings only: write the text as one string, with each value in "${...}".
  = write: return "visits: ${visits}";

error FLET1224: Operator '+' requires two numbers or two Strings, but found 'String' and 'Int': the var calls never holds a String, so this fails whenever the program runs.
  --> .../Examples/Froglet/late-failures/refused/main.flet:44:16
   |
44 |         return "calls: " + calls;
   |                ^^^^^^^^^^^^^^^^^
  = help: Froglet's '+' joins two Strings only: write the text as one string, with each value in "${...}".
  = write: return "calls: ${calls}";

error: Compilation failed: 8 error(s)
```

A global `var` is followed through the whole file, every function included, when it is not exported (`export` or
`internal`: another file could assign it); a captured one through the function that declares it, its lambdas
included. A parameter, a local or a field of the same name anywhere in that text, or one String assigned to it, keeps
the program compiling.

A division by 0 inside the body of a `try` is not refused: the `catch` may be what the program shows
(`Site/examples/reference/statements/try/runtime-errors`). The rebuilt String is a repair to check, not applied: it
is right when the index is inside the String and the new part is a String.

Without `--no-fix`, on a copy, `frog check` writes the four repairs it is certain of and prints them, then reports the
four that are left to the reader (a slice's bounds may be negative or past the end, where `substring` fails; a Set has
no form to write; a divisor is the author's choice; the rebuilt String is to check):

```
fixed main.flet:8 FLET3002 syntax hint.FLET3002.from-to-the-end-is
  - return word.substring(1, word.length);
  + return word.substring(1);
fixed main.flet:16 FLET1224 syntax hint.FLET1224.froglets-joins-two-strings-only-write
  - return "count: " + count;
  + return "count: ${count}";
fixed main.flet:37 FLET1224 syntax hint.FLET1224.froglets-joins-two-strings-only-write
  - return "visits: " + visits;
  + return "visits: ${visits}";
fixed main.flet:44 FLET1224 syntax hint.FLET1224.froglets-joins-two-strings-only-write
  - return "calls: " + calls;
  + return "calls: ${calls}";
fixed 4 in 1 file
error FLET2503: Type 'String' does not support slicing: ...
error FLET2503: Type 'Set' does not support indexing: ...
error FLET2002: Division by zero: ...
error FLET2503: Type 'String' does not support indexed assignment: ...
error: Compilation failed: 4 error(s)
```

What is not refused, because a program that reaches it may run: `s[i]` on a String (the LLVM backend and the web
give the character), an untyped lambda where a typed function is expected, a function that ends without `return`,
`m[k]` on a missing key, `substring(i, i + 1)`; `HANDOVER-late-failures.md` says why for each. The first two fail on
the bytecode backend (FletVm), and `frog check --bytecode` refuses them there (`Examples/Froglet/bytecode-gaps`).

## The check

```bash
Tools/FletSelfHost/tests/late_failures.sh <folder>/frog-next /tmp/late-failures-check <FletVm binary>
```

It runs `main.flet` on the three backends, checks the eight errors of `refused/`, runs `frog fix` on a copy, and checks
that programs near each rule which run (a `var` that also holds a String, a value from a parameter typed `Any`, `s[i]`,
`substring(0, s.length)`, a List's slice, a division by 0 inside `try`, by a variable or by 0.5, a List's and a Map's
index assignment, a global assigned a String in another function, an exported global, a global hidden by a parameter,
a captured `var` another lambda assigns a String...) still compile.
