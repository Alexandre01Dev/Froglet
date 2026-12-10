# Froglet Canon — debt

What lots 1 to 5 left open, with what would close it.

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
- a slice of a narrowed nullable list is refused: canon.net's address parsers return a `[-1]` sentinel list
  instead of `null`;
- a `List<Class>` bound in a `match` arm is `Any` (canon.net's resolver goes through a helper and `?`);
- no Futures, async functions or workers (FLETC1503, FLETC1530): canon.concurrent is VM only.

## Networking and concurrency (lot 3)

- **canon.http's server serves one connection at a time** (blocking accept, no workers on IL and C). Close: workers
  on every tier, then one worker per connection or a pool.
- **WebSocket extensions** (permessage-deflate) are refused. canon.compress has raw DEFLATE now; what is missing is
  a compressor that keeps its window between messages (`client_no_context_takeover` aside).
- **Futures and workers run on the VM only**: typed IL refuses async code (FLETIL1407) and `Worker.spawn`
  (FLET2028 at run time), C refuses both. `Worker.spawn` takes a module-level function or a lambda that captures no
  function value (FLET1981, FLET1982): a generic `parallelMap(f, items)` cannot be written.

## Cryptography, compression, databases, TLS (lot 4)

- **frogsys has dependencies since ABI 4**: ring, rustls (ring provider, TLS 1.2 and 1.3), webpki-roots,
  libsqlite3-sys (bundled SQLite) and zstd, all in Cargo.lock so that `cargo build --offline` still works. A first
  build compiles SQLite and ring's C and assembly: about 25 s, and a C compiler is needed (MSVC or clang).
- **TLS**: the client trusts the Mozilla roots of webpki-roots, frozen at the crate's version, not the system's
  store; no client certificates, no session resumption across connections, no OCSP. The handshake is driven by the
  owner of the stream (`handshake(false)` step by step, or `wait`); canon.http's server makes it block per
  connection like the rest. The tests run a 100-year test CA and a leaf for localhost/127.0.0.1 on loopback: no
  test reaches the network.
- **canon.crypto**: X25519 keys are ephemeral only (ring: one agreement per key); no RSA, no ECDSA, no Argon2 or
  scrypt (PBKDF2 only); no streaming AEAD.
- **canon.compress**: DEFLATE has no lazy matching (about 8% larger than zlib at level 6); `inflate` holds the
  whole output in memory; zip64, encrypted zip entries, data descriptors on write, methods other than stored and
  DEFLATE are refused; zip names are read as UTF-8 even without flag 11 (CP437 is not decoded).
- **canon.db**: no user functions, no blob streaming, no backup API, no `Database` shared between workers (SQLite's
  serialized mode is on, but canon.concurrent's workers are VM only). A read-only shared memory database ignores
  SQLite's read-only flag: canon.db sets `PRAGMA query_only` on every read-only connection.
- **The native tier**: an enum whose payload is a list (`Blob(List<UInt8>)`) has no C representation (FLETC1501):
  canon.db's `DbValue` is a class with a type and one field per storage class.

## Pictures and localization (lot 5)

- **canon.image**: JPEG is read only (no encoder), baseline and extended sequential only: progressive JPEG, which
  many web pictures are, gives `Unsupported`; chroma is upsampled by repetition, not libjpeg's triangle filter; no
  GIF, WebP or BMP codec; no resizing or colour management. Decoding is Froglet arithmetic without bit operators:
  a megapixel takes seconds on the VM.
- **canon.i18n**: four languages, their data written in the module, not read from CLDR's files: a fifth language
  means its rules and patterns by hand (or a generator from CLDR JSON). No currencies, units, relative times
  ("in 3 days"), time zone names, compact numbers ("1,2 k") or non-Gregorian calendars; French's `many` for
  compact exponents (`1,2 M`) is never selected, since numbers are never written compact.
- Froglet strings have no `\u` escape: the no-break spaces and the direction marks are built from their
  UTF-8 bytes.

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
- `on` is reserved too (a parameter named `on` is refused); `return` is refused inside a `match` arm used as an
  expression (canon.http converts errors with small functions and `?`); String has no `lastIndexOf`; there is no
  `is Err` / `is Enum.Variant` test (a `match` instead); `f()?.field` reads as optional chaining;
- IL: `(f()?) ?? x` and a `match` expression whose arm calls a method inside a `using` + `while` give
  "incompatible IL stacks" (FLETIL1305): written as separate statements;
- a `[]` default parameter value is `List<Any>` (FLET1216): canon.ws takes `List<String>? = null`.
- `==` on two lists compares their identity, not their elements (a `same` helper in the tests); a `List<Int>`
  literal is not taken as `List<UInt8>` for an enum payload (FLET1215); there is no `Int.parse` (canon.text's
  `parseInt` / `parseIntOrNull`);
- IL: a call whose argument ends with `?` (`lines(db.query(…)?)`) "returns with extra values on its IL stack"
  (FLETIL1604): a local first.
