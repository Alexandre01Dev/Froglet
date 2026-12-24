# Every language and format Froglet talks with

Three ideas are enough for all of this page:

- **A file of another language is a module.** Put it beside your program, say its language, import what it holds.
- **A Froglet file is a package.** `frog build --lib --for <language>` makes one that people of that language install and use as any other.
- **A data file is a module too**, whose fields are checked when compiling.

## Languages

| Language | Froglet calls it | It calls Froglet | What must be installed |
|---|---|---|---|
| C | `using interop.c;` and `import physics.{step}`, for `physics.h` and `physics.c` | `frog build --lib` | a C compiler |
| C++ | the same, behind a header in C | `--for cpp` | a C++ compiler |
| Rust | `using interop.rust;`, a `.rs` file or a crate | `--for rust` | Rust |
| Python | `using interop.python;`, a `.py` file or any module of Python | `--for python` | Python 3.9 or later, 3.10 for a package made by frog |
| Java | `using interop.java;`, a `.java` file, a class of the JDK or a jar of Maven Central | `--for java`, or `--target jvm` for a jar without native code | a JDK, 8 or later |
| C# | `using interop.csharp;`, a `.cs` file, a class of .NET or a package of NuGet | `--for csharp` | the .NET SDK 10 |
| Go, Swift, Zig, Nim | one command of theirs makes a C library, imported as C is | `--for go`, `swift`, `zig`, `nim` | the language |
| Kotlin | no | the library of `--for java` | Kotlin and a JDK |
| TypeScript | `using interop.typescript;` and a `.ts` file, compiled by Froglet itself ([typescript.md](typescript.md)) | `--for javascript`, with its types | nothing; Node 18 or later, or Deno, to call Froglet |
| JavaScript | no; Froglet itself runs in a web page | `--for javascript`, with its types | Node 18 or later, or Deno |
| Ruby, PHP, Lua | no | `--for ruby`, `php`, `lua` | the language |
| Dart | no | `--for dart` | Dart 3.10 or later |
| R, Julia, Fortran, any other | when it makes a C library | through the C library of `frog build --lib` and its header | the language |

"No" is for calling a function of the language. A program in any language can be started, and what it prints read, with `std.process`.

Read more: [C, C++, Rust, Go, Swift, Zig, Nim](interop.md), [Python](python.md), [Java](java.md), [C#](csharp.md), and for the other direction,
[libraries](libraries.md). `--for all` makes the packages of every language at once.

All of this was run on a Mac with an Apple processor, and not yet on Linux, on Windows or on a Mac with an Intel processor. On Windows,
`frog add python` and `frog add csharp` refuse to start.

Nobody who uses a package made by frog needs frog. A native package is for one system and one processor; a jar of `--target jvm` is for all.

## Packages of other languages

`frog search`, `frog add`, `frog update` and `frog remove` work with crates.io (`rust`), PyPI (`python`), Maven Central (`java`), NuGet (`csharp`) and the C libraries
of the machine (`c`). `frog.lock` pins what was added. See [packages of other languages](foreign-packages.md).

## Formats

| Format | While the program runs | As a module, checked when compiling |
|---|---|---|
| JSON | `std.json` | `include "settings.json" using interop.json as settings;` |
| CSV | `std.csv` | `using interop.csv` |
| TOML | `std.toml` | `using interop.toml` |
| YAML | `std.yaml` | `using interop.yaml` |
| XML | `std.xml` | `using interop.xml` |
| INI | `std.ini` | `using interop.ini` |
| KDL | `std.kdl` | `using interop.kdl` |
| `.env` | `std.dotenv` | `using interop.env` |

What each reader takes and refuses is in [Data in Froglet](../DATA.md).

## Other ways

| You want | You type |
|---|---|
| a web page | `frog build --target web main.flet` ([web.md](web.md)) |
| a command that pip installs | `frog build --for python main.flet` ([libraries.md](libraries.md#a-whole-program-for-pip-or-npm)) |
| a command that npm installs | `frog build --for javascript main.flet` |
| a program that runs where Java is | `frog build --target jvm main.flet` ([java.md](java.md)) |
| a C library and its header | `frog build --lib scoring.flet` ([c-abi.md](c-abi.md)) |
| a C library called without its header | `extern`, by hand ([ffi-ownership.md](ffi-ownership.md)) |
| another program, started and read | `std.process` |

Not in the frog written in Froglet yet, only in the first one, in C#: `std.http`, a small server, and `compute fun`, which makes WebAssembly.

Small programs to run, one for each language: [`Examples/Interop`](../../Examples/Interop).
