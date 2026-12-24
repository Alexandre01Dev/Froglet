# Froglet with other languages

Everything that Froglet talks with, formats too, in one table: [Docs/froglet/languages.md](../../Docs/froglet/languages.md).

Each folder is a small program to read in a minute. `cd` into it and type the command: nothing else is to be set up, but the
language's own tools.

## Another language, called from Froglet

Put the file beside your program, say its language (`using interop.c;`) and import it.

| Folder | What is beside `main.flet` | Type | It needs |
|---|---|---|---|
| [c](c) | `physics.h` and `physics.c` | `frog run main.flet` | nothing |
| [cpp](cpp) | `words.cpp`, and `words.h` in C | `frog run main.flet` | nothing |
| [rust](rust) | `words.rs` | `frog run main.flet` | [Rust](https://rustup.rs) |
| [python](python) | `tools.py` | `frog run main.flet` | Python 3.9 or later |
| [java](java) | `Geometry.java` | `frog run main.flet` | a JDK, 8 or later |
| [csharp](csharp) | `Tools.cs` | `frog run main.flet` | the .NET SDK, 10 or later |
| [typescript](typescript) | `cart.ts`, and `app.ts`, a program in TypeScript alone | `frog run main.flet`, `frog run app.ts` | nothing |
| [go](go) | `libgreet.h` and its library, which Go makes of `greet.go` | the two commands at the top of `main.flet` | Go |
| [swift](swift) | `libgreet.h` and its library, which Swift makes of `greet.swift` | the two commands at the top of `main.flet` | Swift 6.3 or later |
| [zig](zig) | `libgreet.h`, and its library, which Zig makes of `greet.zig` | the two commands at the top of `main.flet` | Zig |
| [nim](nim) | `libgreet.h`, and its library, which Nim makes of `greet.nim` | the two commands at the top of `main.flet` | Nim |
| [packages](packages) | nothing: `project.pad` asks for `regex`, a crate, as `frog add rust regex` wrote it | `frog install`, then `frog run main.flet` | [Rust](https://rustup.rs) |

`frog search` and `frog add` do the same for the packages of PyPI, Maven Central and NuGet:
[Docs/froglet/foreign-packages.md](../../Docs/froglet/foreign-packages.md).

Any language that makes a C library is called as Go is:
[Docs/froglet/interop.md](../../Docs/froglet/interop.md).

## Froglet, called from another language

| Folder | What you get | Type |
|---|---|---|
| [library](library) | `scoring.flet` as a package of Python, C#, Java, JavaScript, Go, Swift, Ruby, PHP, Lua, Zig, Nim, Dart, C++ and Rust, and a program in each that uses it | `frog build --lib --for all scoring.flet` |
| [kotlin](kotlin) | the same library in a Kotlin program | the three commands at the top of `Main.kt` |
| [../Froglet/c_library](../Froglet/c_library) | the C library itself, with its header, and programs in C, Python and Rust that call it as it is | `frog build --lib scoring.flet` |
| [java-jar](java-jar) | `scoring.flet` as a jar for a Java program, and a Froglet program as a jar | `frog build --lib --target jvm scoring.flet`, `frog run --target jvm main.flet` |

[Docs/froglet/libraries.md](../../Docs/froglet/libraries.md) says what each language gets, and how a whole program is made into a
command that `pip` or `npm` installs.

Every folder is run by `Tools/FrogCliSelfHost/tests/Foreign.sh`, which compares what it prints with its `expected.txt`.
