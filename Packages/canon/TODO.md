# Froglet Canon — debt

What lot 1 left open, with what would close it.

## Packaging

- **The pack `canon` was not published end to end.** `Examples/canon/run-lines.sh` publishes the eight packages to a
  local frogpkg, but the frogpkg build used (2026-12-06) reads the pack's block-format manifest wrongly
  (`version = "0.1.0"` taken as `= "0.1.0"`). Rebuilding frogpkg needs a LilyFrame checkout (`LILYFRAME_ROOT`).
  Close: run the script with a current frogpkg.
- **A user of a package over canon.sys has to `frog add canon.sys`.** frogsys is a cargo crate, and frog runs cargo
  only for a package added by name; frog.lock then remembers it. Close: publish prebuilt frogsys libraries per
  platform (`native frogsys win-x64 …` with their SHA-256, and the import library on Windows), so that cargo is only
  the fallback.
- **The upstream URL of canon.sys** is the repository's private address until the project has a public one.

## frog

- On the VM, `frog run` calls `main` only with `--entry main` or a `startup { file = …, function = main }` line;
  natively it calls it by itself.
- `frog run --native` on Windows needs the MSVC environment (vcvars) for the C runtime and the import libraries.

## The native tier (C backend, CCMEL)

Worked around in Canon, and marked "VM and IL only" where there is no way around:

- no `is` (TypeIs) and no cast of a list or a map: canon.log and canon.test use `typeOf`;
- no list or map as `Any`, no generic list (`List<T>` is erased), no `ReadList`/`ReadMap` view of another element
  type, no iteration of a nullable map: `canon.test.expectDeepEqual` / `expectListEqual` and the map forms of
  canon.log (`write`, `with`) are VM and IL only;
- no nullable `Error` local;
- a runtime error (an index out of bounds) is not caught by `catch`: it ends the program;
- `print` writes through the program's C runtime, which frogsys (another C runtime on Windows) cannot flush: a
  program that ends with `canon.process.exit` writes with `writeOut` / `writeErr`.
- a recursive enum (`enum Json { Array(List<Json>) … }`) makes the C compiler overflow its stack
  (CValueModel.TryGetSumLayout and IsBoxedValue call each other): canon.data's `Value` is a class for that reason;
- a user class named `Node` fails the return type check at run time (FLET2006 on `return Ok(node)`): canon.regex
  names it `PatternNode`;
- `List<Map<K, V>>` indexed in a caller is `Any` (FLETC1510): canon.data.csv gives a `Table` class instead;
- `m[k] = if (c) a else b` is refused ("index reference held across a jump"): written with a local;
- printing an instance fails (FLET9032, no identity number).

## The language (all tiers)

- no `\u{…}` or `\0` escape, no `?:`, no exponent in float literals, no `<` on strings (`canon.text.compare`);
- `[]` and `{}` literals are not typed by the parameter they are passed to; no enum or object default values; a
  field default must be a literal (`-1` is refused); no writable `Never`;
- no renaming in an import list (`include … as …` instead); a line cannot start with `+` or `.`; an extern's
  parameters must be on one line;
- `Map.set` refuses an `Any?` value where `m[k] = v` takes it; the methods of a class that is not imported are not
  found; generic parameters are not inferred through `ReadMap<K, V>`; `emit` and `equals` are reserved;
- no bit operators (`& | ^ << >>`): canon.math, canon.math.random and canon.math.uuid use arithmetic; no `UInt8(x)`
  (a typed local instead); the smallest Int cannot be written as a literal; an enum default parameter is refused
  (`Decimal.divide` takes its `Rounding`); no `match` on a nullable; `x ?? d` refused once `x` is narrowed;
  no `split` on String; `Float(duration)` is refused (through an `Any` local);
- IL: a module `const`, even a literal, is not readable from a function compiled alone (the test harness's path,
  FLETIL1301): the lot-2 modules write their constants as numbers;
- IL: `?` inside a call's arguments or on the right of a field assignment (FLETIL1604); a `const` whose value is an
  expression (FLETIL1301).
