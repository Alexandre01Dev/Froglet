# Packages of other languages

What is on crates.io, PyPI, Maven Central and NuGet can be called from a Froglet program. `frog` finds a package, adds it to your
project, and the program imports it by its name: there is no binding to write, and none to generate.

```text
$ frog search rust regex
Rust, from crates.io
  regex                  1.13.2  1.6 billion downloads  An implementation of regular expressions for Rust. This implementation uses…
  lazy-regex             3.6.2   54 million downloads   lazy static regular expressions checked at compile time
  ...
$ frog add rust regex
Added rust:regex 1.13.2
  project.pad  "rust:regex" = "1.13" (this file is new)
  frog.lock    its version and its hash; the same for 4 that it needs: aho-corasick 1.1.5, memchr 2.8.4, regex-automata 0.4.19, regex-syntax 0.8.12
  A crate is compiled into your program and runs with your rights.
  To use it: import rust "regex" as regex, or `use regex::...;` in a .rs file of the project.
  What it offers: frog doc rust:regex
```

```froglet
import rust "regex" as regex

match (regex.Regex.new("[a-z]+@[a-z]+\\.org")) {
    Ok(pattern) => {
        for (found in pattern.find_iter("write to ann@example.org or bob@example.org")) {
            print("${found.as_str} from ${found.start} to ${found.end}");
        }
    },
    Err(error) => print("wrong pattern: ${error}")
}
```

```text
$ frog run main.flet
ann@example.org from 9 to 24
bob@example.org from 28 to 43
```

`regex.Regex.new(...)` keeps its name because it may fail: it gives a `Result`. A type whose `new` gives the object itself is made with its own name,
`words.Bag()`.

[`Examples/Interop/packages`](../../Examples/Interop/packages) is this program. What crosses between the languages, and how, is on the
pages of each: [Rust and C](interop.md), [Python](python.md), [Java](java.md), [C#](csharp.md).

## The commands

| You type | It does |
|---|---|
| `frog search rust regex` | finds packages: the name, the newest version, how much it is used, what it is. Without a language, a few of each. |
| `frog add rust regex` | adds the newest version. `regex@=1.10.6` asks for another, `--features a,b` for parts of a crate that are not there by default. Several names add several packages. |
| `frog doc rust:regex` | shows what a package offers to Froglet, and what it cannot with the reason. `frog doc rust:regex find`: the names that hold a word. |
| `frog remove rust regex` | takes it out, with what only it needed |
| `frog update` | moves to the newest versions that `project.pad` allows: all, those of a language (`frog update rust`), or one (`frog update rust regex`) |
| `frog install` | brings what `frog.lock` pins to a machine that has the project and not its packages |
| `frog list` | shows the packages, and what each one needs |

The languages are `rust`, `python`, `java`, `csharp` and `c`. `--offline` works with what is on the machine already.

## In each language

**Rust.** `import rust "regex" as regex` offers what the crate declares at its root, and `import rust "regex::bytes" as bytes` one of its
modules. A `.rs` file of the project writes `use regex::Regex;`. A generic function has no form of its own in the crate: write the
one you need in a `.rs` file, and import that. What borrows from the text it was found in, as a match does, is read at once into a record. cargo
chooses the versions and compiles the crates: it comes with [Rust](https://rustup.rs). The crates that a Cargo package of the
project asks for, in its own `Cargo.toml`, are pinned by `frog install` with the others. It takes them from crates.io or from a folder, `{ path = "../shapes" }`:
one that names a Git repository or another registry is refused, and that address is not asked.

**Python.** `import python "numpy" as np`, or `import numpy` in a `.py` file of the project. The packages go in `.venv`, a virtual environment
beside `project.pad`, which every program of the project then uses; pip, the one that comes with Python, puts them there. A module may have
another name than its package: `frog add` says which.

**Java.** A library is named as Maven names it, `frog add java com.google.guava:guava`. A program imports its classes, and
`frog doc java:com.google.guava:guava` lists them:

```froglet
import java "com.google.common.base.Splitter"

print(Splitter.on_(",").trimResults().splitToList("a fly, a pond , a frog"));      // [a fly, a pond, a frog]
```

[coursier](https://get-coursier.io) finds what the library needs; frog takes it from Maven Central the first time, 12 MB. The jars go inside the
program.

**C#.** `frog add csharp Humanizer.Core`, then the types of the package by their names, which `frog doc csharp:Humanizer.Core` lists, or `using` in a `.cs`
file of the project:

```froglet
import csharp "Humanizer.TimeSpanHumanizeExtensions" as spans

print(spans.Humanize(1814400s));      // 3 weeks
```

The .NET SDK downloads the packages, and their libraries go inside the program.

**C.** A library of C is the system's, and frog installs nothing there. `frog add c zstd` gives the command that installs it on this system; once it is there, the header
to import, and it writes the `native` line of `project.pad` when the library is not called as its header is:

```text
$ frog add c zstd
zstd is on this machine: /opt/homebrew/opt/zstd/include/zstd.h
  To use it: import c "zstd.h" as zstd
  Its other headers: zstd_errors.h, zdict.h
```

## What is written

`project.pad` says what you ask for, and in what versions. You may write these lines yourself:

```froglet
dependencies {
    "rust:regex" = "1.13"
    "rust:serde" { version = "1", features = ["derive"] }
    "python:numpy" = "2.5"
    "java:com.google.guava:guava" = "33.8.0-jre"
    "csharp:Humanizer.Core" = "3.0.10"
}
```

| | A version alone means | Also |
|---|---|---|
| `rust` | `1.13`: 1.13 or later, before 2, as in a Cargo.toml | `=1.13.2`, `>=1.2, <1.5` |
| `python` | `2.5`: 2.5 or later, before 3 | `==2.5.5`, `>=2.1, <3` |
| `java` | that version | |
| `csharp` | that version, or the next one there is | `[3.0.10]`, `[3.0, 4.0)` |

`*` is any version in all of them. `frog.lock` holds the exact version of every package, those that a package needs too, and the hash of what each one holds: keep it in
version control with `project.pad`. The packages of a Froglet library that is a folder of the project are pinned with yours. When both ask for one package, they write the same
versions, else the error names them.

## What is trusted, and when

- **Only `frog search`, `add`, `update`, `remove` and `install` use the network.** A check, the editor, `frog build`, `run` and `test` never do: a package that
  is missing is an error, `FLET1733`, and says `frog install`. A build has cargo compile the crates, offline.
- **What `frog.lock` pins is what a program is built with.** An archive with another hash is refused, whoever gives it. cargo, NuGet and pip then unpack it in folders
  where anything may write: frog notes the hash of each file of a package there, in `~/.frog/held`, and `frog build`, `run` and `test` refuse a package where one
  has changed since (`FLET1396`), but for the `.pyc` that Python writes beside its files; `frog install` puts it back, or says which folder to delete. A jar is read whole each time.
  - A crate that was on the machine before is compared with its archive. A NuGet package that was there before is noted as it is found.
  - Python reads the project's `.venv` when a program runs: it is looked at when the program is built, not each time it starts. A package that a `.venv` had
    before frog filled it, whatever it says it is, is installed again. What else such a folder holds is not frog's: it runs with the program, as the project's code does.
  - A check and the editor start nothing, and only look whether a package is there.
- A version that its author withdrew from crates.io or PyPI is not chosen any more.
- **When the code of a package runs.** A package runs in your program, with your rights. Before that: a crate may have a build script or macros, which run when the program is built,
  and `frog add` says which do. A Python package is taken as a wheel, which only holds files; one that has none for your machine is
  refused until you accept to build it, `--allow-build <name>`. Nothing of a jar or of a NuGet package runs before the program.
- **Nothing of the project's folder runs** when its packages are installed. The tools are started outside of it, so that a `.cargo/config.toml` or a `global.json` that came with a
  folder just cloned has no effect; a `.venv` that came with it is filled by the Python of your machine, and its own never starts, nor is a module of it
  imported. One that is a link, or holds a link to a folder, is refused: packages would be written where it leads. Nor does frog ever start a program of the folder
  that you are in, though your `PATH` has `.` in it.
- `forbid ffi` in `project.pad` refuses these packages, and `frog audit` lists them.
- frog itself sends the words of a search, the names of packages and `User-Agent: frog`, nothing about you or your project. cargo, pip, coursier and NuGet send what they always do.

## A mirror

A company that has its own registry names it in the environment. cargo, pip and NuGet also read their own settings, those of the user and not
those of the project's folder.

| Variable | Instead of |
|---|---|
| `FROG_CRATES_INDEX`, `FROG_CRATES_URL` | crates.io's index, and the site that is searched |
| `FROG_PYPI_URL` | `https://pypi.org` |
| `FROG_MAVEN_URL`, `FROG_MAVEN_SEARCH` | `https://repo1.maven.org/maven2`, and the site that is searched |
| `FROG_NUGET_URL`, `FROG_NUGET_SEARCH` | NuGet's `index.json`, and the service that is searched |

## Limits

- PyPI lets no program search it: `frog search python` looks up the very name, and its usual variants. The search of Maven Central may show an older
  version than its repository has: `frog add java` takes the newest from the repository.
- This was run on a Mac with an Apple processor, Rust 1.100, Python 3.14 and 3.15, Java 27, .NET 10. It was not run on Linux, nor on Windows. On
  Windows, `frog add python` and `frog add csharp` refuse to start.
- A program for Java's machine (`--target jvm`) takes the libraries of Maven and no other package, and a web page takes none.
- Froglet's own registry is not asked: a library written in Froglet is a folder, `physics { path = "../physics" }`.
