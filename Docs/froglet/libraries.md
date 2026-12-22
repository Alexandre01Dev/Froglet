# A Froglet library for Python, C#, Rust and C++

Write a module in Froglet, and other languages use it as if it had been written for them: their types, their errors, their
names, their package manager. The programs of this page are in `Examples/Interop/library/`.

```froglet
// scoring.flet
/// One jump, in centimetres.
export record Jump { distance: Int, height: Int, clean: Bool }

/// The points of a jump: twice as many when the frog lands well.
export fun score(jump: Jump): Int {
    if (jump.distance < 0) {
        throw Error("FOUL", "A frog does not jump backwards.");
    }
    Int points = jump.distance + 2 * jump.height;
    return if (jump.clean) points * 2 else points;
}
```

```bash
frog build --lib --for python scoring.flet
```

```python
from scoring import Jump, score

print(score(Jump(120, 30, clean=True)))   # 360
```

Several languages at once: `--for python,csharp`. All that frog knows: `--for all`. Each gets a folder of its name in `build/`
(`-o` names another). What is not `export` stays inside the library, and nobody who uses it needs frog.

## In each language

### Python

`build/python/` holds the package `scoring`, with its `pyproject.toml`. Put the folder on `PYTHONPATH` to use it as it is. It has
types for editors and checkers (`py.typed`), and needs nothing but Python 3.10 or later (tried with 3.14 and 3.15): not even to
make its wheel, `cd build/python && python3 -c "import make_wheel; make_wheel.build_wheel('.')"`.

```python
from scoring import Card, Jump, ScoringError, podium

kim, lou = Card("Kim"), Card("Lou")
print(kim.add(Jump(120, 30, clean=True)), "points for", kim.player, kim.medal())
print("the best first:", podium([lou, kim]))
try:
    lou.add(Jump(-5, 0, clean=False))
except ScoringError as foul:
    print(foul.code, foul)
```

### C#

`build/csharp/Scoring/` is a .NET project: `dotnet add reference build/csharp/Scoring/Scoring.csproj`, or `dotnet pack` it for
NuGet. It asks for .NET 10. Your project needs no unsafe code and no setting.

```csharp
using Scoring;

using var kim = new Card("Kim");
Console.WriteLine($"{kim.Add(new Jump(120, 30, Clean: true))} points for {kim.Player}");
try { ScoringLibrary.Score(new Jump(-5, 0, Clean: false)); }
catch (ScoringException foul) { Console.WriteLine($"{foul.Code}: {foul.Message}"); }
```

The functions of the module are in the class `ScoringLibrary`: `using static Scoring.ScoringLibrary;` lets you leave it out.

### JavaScript and TypeScript

`frog build --lib --for javascript scoring.flet` makes `build/javascript/scoring/`, an npm package. It needs no other package, and
whoever installs it compiles nothing:

```bash
npm install ./build/javascript/scoring
```

```js
import { Card, podium } from "scoring";       // or: const { Card, podium } = require("scoring");

const kim = new Card("Kim"), lou = new Card("Lou");
console.log(kim.add({ distance: 120, height: 30, clean: true }), "points for", kim.player, kim.medal());
console.log("the best first:", podium([lou, kim]));
try {
    lou.add({ distance: -5, height: 0, clean: false });
} catch (foul) {
    console.log(foul.code, foul.message);     // FOUL A frog does not jump backwards.
}
```

TypeScript and the editors know its types, its overloads and its comments. It is for Node 18 or later (tried with 22 and 24), and
Deno 2 loads it too, with `--allow-ffi --allow-read` (tried with 2.9). Bun should, which was not tried.

| Froglet | JavaScript |
|---|---|
| `Int`, `Int8`... `UInt32`, `Float`, `Float32` | `number` |
| `Int64`, `UInt64` | `bigint`; a parameter takes a `number` too |
| `Bool`, `String` | `boolean`, `string` |
| `T?` | `T`, or `null`; what is given may be `undefined`, or missing |
| `List<T>` | an array; a parameter takes anything that `for (... of ...)` does |
| `List<UInt8>` | a `Uint8Array`, which a `Buffer` of Node is |
| `Map<K, V>`, `Set<T>` | a `Map`, a `Set`; where the keys are texts, a parameter takes `{ kim: 3 }` too |
| a record | an object: `{ distance: 120, height: 30, clean: true }` |
| an enum | a text: `Medal.Gold` is `"Gold"` |
| an enum that holds something | an object with a `kind`, for `switch`: `Move.Run(2.5)` is `{ kind: "Run", value: 2.5 }` |
| a class, an interface | a class, and `instanceof` knows both |
| `fun(A): B`, as a parameter | a function |
| an `Error` thrown, an `Err` | a `ScoringError`: an `Error` with a `code` |

- **Whole numbers are never rounded.** An `Int` has 64 bits and a `number` holds 53 of them. One that does not fit, given or
  received, is a `RangeError`. Where such numbers are usual, identifiers or hashes, write `Int64` in the Froglet file: it is a
  `bigint` here.
- **What takes long has a second form**, `podiumAsync(cards)`, which works on another thread and gives a promise. These calls run
  one after the other, in their order. The library does one thing at a time: a call without `Async` made meanwhile waits, and the
  program with it. A function that is given a function has no such form.
- **An object of a class is let go of** some time after its last use, once the program has a moment: a long loop that never waits
  keeps them all. `using kim = new Card("Kim");` (TypeScript 5.2, Node 24), or `kim.dispose()`, does it at once. The library
  gives back the very object that it was given: `===`, `indexOf` and `Set` work.
- **A function of yours runs on the thread that gave it.** Elsewhere, in an `Async` call or for another worker, it is the error
  `FLET3108`. It may not be `async`: the library does not wait for a promise.
- **Workers** (`node:worker_threads`) import the package as the program does. An object stays with the thread that made it.

To publish it: `npm publish build/javascript/scoring`. The package has the library's name, `my_lib` as `my-lib`. For several
systems, put in its folder `prebuilds/` what each one built: `darwin-arm64/`, `linux-x64/`, `win32-x64/`.

A call that adds two numbers takes 0.1 microsecond on an Apple M2, one that takes and gives a short text 0.4, and one that is
given a list of 1,000 numbers 20.

The other way round, JavaScript makes no library that Froglet could load. Run the script as a program instead:
`process.output("node", ["words.js", "ada"])`, of [std.process](../../Bundled/std.process/README.md), gives what it prints.

### Rust

`build/rust/scoring/` is a crate without dependencies: `cargo add --path build/rust/scoring`. It asks for Rust 1.85 or later, and
was tried with 1.100.

```rust
use scoring::{Card, Jump};

let kim = Card::new("Kim")?;
println!("{}", kim.add(Jump { distance: 120, height: 30, clean: true })?);
```

### C++

`build/cpp/` holds one header, `include/scoring.hpp`, over the C one, and the static library. C++17 or later.

```bash
c++ -std=c++17 -Ibuild/cpp/include main.cpp build/cpp/lib/libscoring.a -o main     # and -lm -lpthread on Linux
```

```cpp
#include "scoring.hpp"

scoring::Card kim("Kim");
std::cout << kim.add({120, 30, true}) << "\n";
```

### C, and every other language

`build/scoring.h` is a C header, and every language that calls C can use it: [c-abi.md](c-abi.md).

## What each type becomes

| Froglet | Python | C# | Rust | C++ |
|---|---|---|---|---|
| `Int` | `int` | `long` | `i64` | `std::int64_t` |
| `Int8`... `UInt64` | `int`, its range checked | `sbyte`... `ulong` | `i8`... `u64` | `std::int8_t`... |
| `Float`, `Float32` | `float` | `double`, `float` | `f64`, `f32` | `double`, `float` |
| `Bool` | `bool` | `bool` | `bool` | `bool` |
| `String` | `str` | `string` | `String`; a parameter `&str` | `std::string`; a parameter `std::string_view` |
| `T?` | `T \| None` | `T?` | `Option<T>` | `std::optional<T>` |
| `List<T>` | `list`; a parameter takes any iterable | `List<T>`; a parameter `IEnumerable<T>` | `Vec<T>`; a parameter `&[T]` | `std::vector<T>` |
| `List<UInt8>` | `bytes` | `byte[]` | `Vec<u8>` | `std::vector<std::uint8_t>` |
| `Map<K, V>` | `dict` | `Dictionary<K, V>` | `HashMap<K, V>` | `std::map<K, V>` |
| `Set<T>` | `set` | `HashSet<T>` | `HashSet<T>` | `std::set<T>` |
| a record | a frozen dataclass | a record | a struct | a struct |
| an enum | an `Enum` | an enum | an enum | an `enum class` |
| an enum that holds something | a class for each case, for `match` | a record for each case, for `switch` | an enum | a struct around a `std::variant` |
| a class, an interface | a class | a class that is `IDisposable`, an interface | a struct | a class |
| `fun(A): B`, as a parameter | any callable | `Func<A, B>`, `Action<A>` | `impl Fn(A) -> Result<B, Error>` | `std::function<B(A)>` |
| an `Error` thrown, an `Err` | `ScoringError` | `ScoringException` | `Result<_, scoring::Error>` | `scoring::Error` |

- **Numbers are checked**: 300 is no `UInt8`, and Froglet holds none above 9223372036854775807, not even as a `UInt64`.
- **Records, lists and maps are copied** each time they cross: changing the one you gave changes nothing in the library. **An
  object of a class is shared**: it stays in the library, and what you hold is a reference to it.
- **Objects are let go of by themselves**, when your language lets go of the reference. C# can do it earlier: `using`, or
  `Dispose()`.
- **Names follow the language**: `maxHeight` is `max_height` in Python, Rust and C++, `MaxHeight` in C#. A name that is a word
  of the language gets a `_` (`lambda_`), or what is usual there (`@class`, `r#type`).
- **Overloads** have a name each in Python and Rust, with the types of their parameters: `area_float`, `area_float_float`. C#
  and C++ have overloads too.
- **Defaults** (`times: Int = 1`) stay defaults, except in Rust, which has none.
- **`///` comments** become the documentation of each language.

## Functions given to the library

A Froglet function that takes a function takes one of your language:

```froglet
export fun each(names: List<String>, say: fun(String): Int): Int { ... }
```

```python
each(["Kim", "Lou"], lambda name: len(name))
```

The library may keep it, as an object with a listener does, and calls it on the thread that called the library. What it raises
passes through the Froglet code, which may catch it, and comes out **as itself**: a `ValueError` stays a `ValueError`. In Rust the
function returns a `Result`: `Ok(3)`, or `Err(scoring::Error::new("NO", "why not"))`.

A function that holds the very object that keeps it keeps both alive for ever: neither language sees the whole circle.

## Errors

A `throw` in Froglet, a division by zero, an index out of a list: all arrive as the error of the language, with a `code` and a
message. The code is the one of the `Error`, `"FOUL"`, or Froglet's own, `"FLET2002"`: compare it, not the message.

What cannot be given is refused before the library sees it, as the language does it: a `TypeError` in Python, an
`ArgumentNullException` in C#. What a language does not check, the library does: a wrong value is an error, not a crash.

## Threads

Any thread may call, with nothing to set up. The library does one thing at a time: a second thread waits. A function that takes
long and could use several cores uses [std.parallel](../../Bundled/std.parallel/README.md) inside.

The library starts at its first call, and stays until the process ends. Two parts of a program that use it, or two packages,
share it; two different Froglet libraries know nothing of each other.

## A module that calls C or Rust

A module that imports a C or a Rust file ([interop.md](interop.md)) makes a library like any other: the file is compiled into it.

## Another system, another processor

frog builds the native library for the machine it runs on. A package for several systems is the same package with the library of
each, built there. So far the packages were tried on macOS only.

| Language | Where each library goes |
|---|---|
| C# | `runtimes/<system>/native/`: `osx-arm64`, `linux-x64`, `win-x64` |
| JavaScript | `prebuilds/<system>-<processor>/`: `darwin-arm64`, `linux-x64`, `win32-x64` |
| Rust | `native/<target>/`: `aarch64-apple-darwin`, `x86_64-unknown-linux-gnu` |
| Python | one package for each system: its folder holds one library |

The version in the packages is the one of `project.pad`, or `0.1.0`.

## A whole program, for pip or npm

A file that exports nothing is a program, and `--for python` or `--for javascript` makes a package of the program itself: a command
that anybody installs with pip or npm, without frog.

```bash
frog build --for python jump-count.flet
pip install build/python
jump-count one two
```

The program in it is the native one: Python is not started when the command runs. A Python program calls it with
`jump_count.run("one", "two")`, which gives what `subprocess.run` does, and `python3 -m jump_count` works too. The name is the one of
the file or of the project, `-` included; `description` and `version` come from `project.pad`. A package is for one system, as above.
With `--native`, a file that has exports is packaged as a program too.

```bash
frog build --for javascript jump-count.flet
npm install -g ./build/javascript/jump-count      # or without -g, in a project, then: npx jump-count one two
jump-count one two
```

Here too the command is the native program, and Node is not started for it. npm refuses to install it on another system. From
JavaScript, `run` waits for its end, and `runAsync` gives a promise:

```js
import { run, runAsync } from "jump-count";

console.log(run(["one", "two"]).stdout);
const { status, stdout, stderr } = await runAsync(["one"], { input: "a text for its input" });
```

## What does not cross

`Any`, a function that is given back or is in a list, a generic or `async` function, a parameter without a type, a `struct`. A
function that needs one stops the build and says which (`FLETC1515`); a method of a class is left out with a warning
(`FLETC1518`), and the package names it in a comment.
