# A foreign file is a module

Design note, 22 December 2026. Asked by the author the same day: drop a file or name a dependency of C, Rust, Python, Java
or C# in a project and call it, with no configuration; the language server understands it at once; and a Froglet library is
as easy to use from those languages, and from many more. Section 7 lists what only the author decides.

## 1. What the developer types

```text
my-game/
  main.flet
  physics.h  physics.c      or  geometry.rs,  tools.py,  Geometry.java,  Tools.cs
```

```froglet
using interop.c;                        // or `using interop.c` in project.pad, or at the end of the import
import physics.{step, Vec2, World}      // or: include physics as p;   or: include "physics.h" as p;

Vec2 at = step(Vec2(x: 0.0, y: 10.0), Vec2(x: 1.0, y: 0.0), 0.5);
```

That is all: no declaration, no line in `project.pad`, no header in the file. A module name finds `physics.flet`, else
`physics.dew`, else the file of another language with that name. This is the rule `.dew` files already follow, and naming the
file by its path is what `include "counter.html" as page;` already does: there is no new syntax.

What is not a file beside the program is named in its own language's words, by the form that exists for Python and Java:

```froglet
import java "com.google.gson.Gson"
import python "numpy" as np
import c "sqlite3.h" as sqlite
import c "physics.h" as raw             // the same form settles which of two files named physics is meant
```

A Java or a C# class is named by its whole name and becomes that class here; a Python module, a crate or a header is a module, and
takes an alias.

A package of another language is one line of `project.pad`, under the language and the name its registry gives it, `"rust:regex" = "1.13"`,
which `frog add rust regex` writes. `frog.lock` pins every package that comes with it, each with its hash, in one form for all languages.
The language's own tool (cargo, pip, coursier, NuGet) chooses and downloads; `frog search`, `add`, `update` and `install` are the only
commands that reach the network. A library compiled elsewhere, by Go or Zig, needs no more than its header beside it.

## 2. What frog works out alone

One pipeline for every language. Only the first and the third steps know which one it is.

1. **Read** (`Tools/FletSelfHost/Foreign/<Language>Reader.flet`). The declarations and their comments, from the text, in
   Froglet. No process starts, nothing of the project runs: `frog check` and the language server do the same thing, and the
   rule of `Docs/froglet/security.md` holds. SQLite's header takes 48 ms.
2. **Write the module** (`ForeignModel.flet`, `ForeignModuleText.flet`). What was read becomes ordinary Froglet source, which
   the compiler checks and the editor reads as any other, with the place of every name in the foreign file.
3. **Write the shim** (`<Language>Plan.flet`). A small file in the foreign language, or in C, that includes the real file and
   makes the calls. The foreign compiler therefore checks the functions step 1 read: for C, one exact type assertion for each. Constants and the fields of a struct are not checked.
4. **Build**. The shim and the file are compiled with the program, and kept until one of them changes. C and Rust are linked
   in. The Python, JVM and .NET runtimes are loaded by the first call that needs them.

Every shim has one signature, `(module, arguments, result, status)`, and works on the program's own values through
`Tools/FletLlvm/runtime/fletllvm-foreign.h`. So a list, a record, an enum with parts, an error or a function crosses in every
language, not only what fits a C register.

### What crosses

| Froglet | C | Rust | Python | Java | C# |
|---|---|---|---|---|---|
| Int, Float, Bool | numbers, enums, `bool` | numbers, `bool` | `int`, `float`, `bool` | primitives, their boxes | the same |
| String | `char *`, `char[n]` | `String`, `&str`, `char` | `str` | `String`, `char` | `string`, `char` |
| T? | a pointer that may be NULL | `Option<T>` | `T \| None` | `@Nullable`, `Optional` | `T?` |
| List, Set, Map | pointer and length, `T[n]` | `Vec`, slices, `HashMap`... | `list`, `set`, `dict` | arrays, `List`, `Set`, `Map` | arrays, `List`, `Dictionary`... |
| record | a struct, by value or pointer | a struct of `pub` fields | a dataclass | a `record` | a `record`, a struct |
| enum | constants | an enum, with its parts | `Enum` | an enum | an enum |
| class | a struct behind a pointer | a struct with methods | a class | a class | a class |
| function | a function pointer | `Fn`, `Box<dyn Fn>` | a callable | a functional interface | a delegate |
| Result, Error | | `Result`, a panic | an exception | an exception | an exception |
| Any | | | what has no annotation | | |

Names are the foreign file's own, so that its documentation still applies. Numbers show their width where a value is given
(`dt: Float32`), and are plain Int and Float everywhere else.

What frog has to assume, because the source does not say it (may this pointer be NULL? who frees it? is this function kept
after the call?), is shown with the function, never hidden. What cannot cross is left out with a reason, which the error of the
line that uses it repeats: `` `log_all` (physics.h:48) cannot be used from Froglet: it takes `...` ``.

## 3. What the editor shows

Completion after `physics.`, signatures while typing, the comment of the foreign file on hover, "go to definition" into the
foreign file at the right line, and errors as in Froglet code. An edit of `physics.h` shows at once. Names that cannot be used
come last in the list, with their reason.

## 4. Memory and errors

- Values are copied: nobody shares or frees anything.
- An object of the other side is held by an instance of a Froglet class. It is let go when the last use of that instance is
  gone, at that moment, since Froglet counts references; `dispose()` does it sooner. Using it afterwards is `FLET3107`, never a
  dangling pointer, and nothing lets it go inside a call that uses it. A Rust object keeps Rust's rule when the program runs: changed
  by one call, it cannot be read inside it.
- **C is the exception**: frog lets go of nothing on its own. C does not say who keeps a pointer, and common libraries keep or take the
  ones they are given (cJSON's `AddItemToObject`, SDL's renderer and its window, libcurl's lists): a guess that is wrong frees memory in use. The
  program says it, with `using`, `dispose()` or the library's own function; or the header does, with
  `__attribute__((malloc(world_free, 1)))`. A leak is what C programmers expect, a crash is not.
- **C writes only where there is room.** Which number counts which pointer is found once for the whole function
  (`Foreign/CCounts.flet`). Lists that share a count are held to one length; a pointer that C writes through and that nothing counts is one value, or
  the function is left out. A guard follows what C writes in: a function that goes past it stops the program with its name.
- A text that C returns is copied, and freed only when it is sure that it is the caller's: the header says it or has a function that frees it, or the
  body is an exact list of plain uses (`Foreign/COwnership.flet`). Anything else is a leak, which is not a crash.
- **What C keeps of what it is given** is found in the C files of the project (`Foreign/CKeeping.flet`), and is a copy that stays. A doubt is a yes.
  Each parameter is followed through its body, by the name it has there and not the header's: into variables, fields, copies by `memcpy`, and the
  functions that it is given to, in whatever file they are. The same reading says what C frees, and what is several values where the header shows one pointer.
  A struct of the body that holds it is followed by its fields: `stream.out = dest; ... free(stream.state)` frees nothing of `dest`. The address of such a
  struct is worth nothing after the body, so a function that keeps it keeps nothing; and what it holds is let go when the body ends it, by a function whose name says so.
  Without this, `compress` of zlib and `stbi_load` of stb_image were refused.
- A list, and only a list, is lent and not kept when it is given to a function whose body frog cannot read: graphics programs give one at each frame, and a copy that stays each time
  would fill the memory. The guide says it.
- A foreign failure is a Froglet `Error` whose code is its type's name (`ValueError`, `IllegalArgumentException`, `Panic`). None
  crosses C: that would end the process in .NET and Java.
- **frog reads C without a compiler, and the compiler checks it.** The glue holds one `_Static_assert` for each struct and scalar name that was read, and for each
  constant that the program names: a header that decides something frog does not know stops the build with the name, and never gives a wrong value. A constant that the program does
  not name stops nothing: large headers have a few that no reader without a compiler gets right. The bodies are not checked so: what the compilers and the C library define is
  listed for each system (`Foreign/CSystemMacros.flet`), for frog to read the branch of an `#if` that is compiled.
- A Froglet function given to the other side is known there by a number. One called after it was let go, or from another
  thread, stops the program with a message (`FLET3108`) instead of running freed memory. A C function that has no `void *` to give it back, and that
  keeps it, is given one of 64 functions of the glue, each for one Froglet function.

## 5. The other direction

`frog build --lib` makes a C library and its header, and the description of what it offers, `<name>.api.json`. A small writer per
language (`Tools/FrogCliSelfHost/src/Cli/Bindings/`) turns that description, and nothing else, into the library that language expects: types,
objects that let go by themselves, errors as that language raises them, documentation, and the layout its package manager reads. C++, C#,
Python and Rust first, then JavaScript and TypeScript, Go, Swift, Java, Kotlin, Zig, Nim, Dart, Ruby, PHP and Lua. Any other language that
calls C uses the header. A call takes three roads only: a number as it is, a text or a struct by a pointer, everything else as bytes in one simple
form, which each writer reads in thirty lines.

A file that exports nothing is a program, and `frog build --for python` packages the program itself, for `pip install`.

Java works in two modes, on Java 8 and later: from a native program through JNI, and compiled to classes in a jar
(`--target jvm`), where a call is a plain `invokestatic`.

## 6. Approaches compared

| | A. Bindings written to disk | B. Dynamic bridge | C. Everything as bytes | D. This one |
|---|---|---|---|---|
| Known from | bindgen, jextract, `frog bind` | PyCall, MetaCall, nimpy | UniFFI, WIT | Swift's importer, Kotlin and Java, PyO3's traits |
| The developer | runs a tool, commits its output, runs it again | names the function in a string | writes an interface file or marks the source | drops the file |
| Types checked | yes, until the header changes | no | yes | yes, by both compilers |
| Editor | sees generated code | sees nothing | sees generated code | sees the foreign file |
| Lists, records, errors | by hand | at run time | copied through a buffer, twice | copied once |
| Cost | stale files | wrong calls found by users | an encoder and a decoder per type and language | a reader per language |

A stays for the author of a package who wants a reviewed, committed binding. B is what an untyped Python function gets, as
`Any`. C is right between two languages that know nothing of each other; here one side is always Froglet's own runtime.

Two ways to read C were measured. Clang's JSON tree weighs 54 times the text, has no stable form, needs clang (zig's refuses
it) and starts a process. Our own reader needs none of that; the risk, reading a type wrongly, is closed by the assertions:
without them 11 planted misreadings out of 18 passed in silence.

The way to name the file was compared too. Kotlin finds the `.java` files of its project and imports their classes; D's `import
hello;` finds `hello.c`; Carbon writes `import Cpp library "circle.h";`; Bun, Go, Nim and V have the developer declare each function again, in a
call, a comment or a pragma. The first two are the shortest because an import says what it wants, not how it is made: that is the
form chosen here, with the file's own name as the other way.

## 7. For the author to decide

Built as proposed here, on a branch; each can still be decided otherwise.

1. **Consent.** Decided by the author on 2026-12-23: the language is announced, `using interop.python;` above a file's imports, `using interop.python` in
   `project.pad`, or on the line (`FLET1399` without one, which `frog check` repairs), so that a reader sees that a file is not all Froglet. `forbid` and
   `capabilities` still refuse it; an installed package still declares `capabilities ffi`, which the project grants. `interop python`, the C# frog's line, means the same.
2. **New words in `import <language> "..."`**: `c`, `rust`, `csharp`, beside `python` and `java`; and `include "physics.h" as p;`, as for a page.
   No other syntax.
3. **C frees nothing by itself.** Safer, and as C is; the cost is a leak when a program forgets `using` or `dispose()`.
4. **Packages.** One command for five registries, each language's own tool underneath, and coursier for Maven, whose rules differ from one
   version to the next, rather than Maven rewritten in Froglet.
5. **The library's runtime.** Any thread may call and let go of an object; the library does one thing at a time. The C header only gained.

## 8. Limits

- C: `...`, unions and macros with parameters are left out. C++ goes through a C header; the `.cpp` beside it is compiled, and its
  exceptions are Froglet's errors.
- Rust: generic, `async` and `unsafe` functions are left out, and so is what a macro writes. One file is a module of the shim's
  crate: `crate::` paths need a Cargo project.
- One Python, one JVM and one .NET per process. Python runs one thread at a time.
- A web page runs none of this (`FLET1395`). A bytecode file cannot carry it (`CCMEL04`).
- The build needs the foreign language's compiler; `frog check` and the editor do not.
