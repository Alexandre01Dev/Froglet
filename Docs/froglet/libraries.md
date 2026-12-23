# A Froglet library for other languages

Write a module in Froglet, and other languages use it as if it had been written for them: their types, their errors, their
names, their package manager. The programs of this page are in `Examples/Interop/library/`.

The beginning of `scoring.flet`; the rest of it, the class `Card`, the enum `Medal` and `podium`, which the sections below use too, is in
[`Examples/Interop/library/scoring.flet`](../../Examples/Interop/library/scoring.flet):

```froglet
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

Its types, its overloads and the comments of the Froglet file are there for TypeScript, which was tried with 6.0, and for the
editors. It is for Node 18 or later (tried with 22 and 24), and Deno 2 loads it too, with `--allow-ffi --allow-read` (tried with
2.9). The same programs give the same answers in Bun 1.5.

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
  keeps them all, and the engine does not see how much memory the library holds. `using kim = new Card("Kim");` (TypeScript 5.2,
  Node 24), or `kim.dispose()`, does it at once: do so for what is large.
- **The library gives back the very object that it was given**: `===`, `indexOf` and `Set` work. A class of yours may extend one of
  the library's, which goes on calling its own methods, not those that yours redefines.
- **A function of yours runs on the thread that gave it.** Elsewhere, in an `Async` call or for another worker, it is the error
  `FLET3108`. It may not be `async`: the library does not wait for a promise.
- **Workers** (`node:worker_threads`) import the package as the program does. An object stays with the thread that made it: to post
  it to another is an error (before Node 22.10, it arrives empty).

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

### Java and Kotlin

`build/java/` holds `scoring.jar`, which is all that a program needs, and `scoring-sources.jar`, which shows its comments in an editor.
Whoever uses it needs Java 8 or later, and nothing else (tried with Java 8, 25 and 27, and Kotlin 2.5).

```java
import dev.froglet.FrogletException;
import scoring.*;

Card kim = new Card("Kim");
System.out.println(kim.add(new Jump(120, 30, true)) + " points for " + kim.getPlayer());
try { kim.add(new Jump(-5, 0, false)); }
catch (FrogletException foul) { System.out.println(foul.code() + ": " + foul.getMessage()); }
```

```bash
javac -cp build/java/scoring.jar Main.java
java --enable-native-access=ALL-UNNAMED -cp build/java/scoring.jar:. Main        # ; instead of : on Windows
```

The functions of the module are the static methods of one class, named after the file: `Scoring.podium(cards)`. The names and the types are
those of [java.md](java.md#a-module-for-java-programs), and so are `--java-package com.acme.games` and `--class Rules`.

**Two jars.** The other one, `frog build --lib --target jvm scoring.flet`, is the library compiled to Java's own classes. Both have the same
classes, names and signatures: a program changes from one to the other as it is.

| | `--target jvm` | `--for java` |
|---|---|---|
| Runs on | every system that has Java | the systems whose library is in the jar |
| A module that calls C or Rust | refused | yes |
| A function that computes for long | as fast as Java | as fast as a native program |
| A call that adds two numbers | nothing that can be measured | 0.06 µs |
| A text of 30 letters there and back | 0.001 µs | 0.8 µs |
| A list of 1,000 numbers there, and their sum | 12 µs | 14 µs |

(Measured with Java 25 on an Apple M2 that was busy with other work.) When in doubt, take the first.

**In Kotlin** the same jar reads as Kotlin does: `kim.player`, `kim.points = 3`, a lambda for a function. What may be null is `Medal?`, and
what may not refuses null when the program is compiled. An enum goes in a `when` without an `else`.

```kotlin
val kim = Card("Kim")
println("${kim.add(Jump(120, 30, true))} points for ${kim.player}")
val prize = when (kim.medal()) {
    Medal.Gold -> "a golden fly"
    Medal.Silver, Medal.Bronze -> "a fly"
    null -> "nothing yet"
}
```

- **`--enable-native-access=ALL-UNNAMED`** tells Java 24 and later that the program knows of the library: without it they print a warning, and a
  later Java will refuse. Java 8 to 16 do not know the option: leave it out. The jar of a program can hold it instead, in its manifest:
  `Enable-Native-Access: ALL-UNNAMED`. For a program made of modules, the jar is the module `scoring`, and the option is
  `--enable-native-access=scoring`.
- **The library is copied out of the jar** by the first call, into the folder where the system keeps what can be made again:
  `~/Library/Caches/froglet`, `~/.cache/froglet`, `%LOCALAPPDATA%\froglet`. `java -Dfroglet.native=<folder>` names another.
- **Objects.** One object of the library is one object of Java: `==` finds it again in what a function gives. It is let go of when Java's
  collector finds that nothing holds it. That can be late for an object that is large in the library and small in Java, an image for
  instance: `dev.froglet.Froglet.release(image)` lets go of it at once.
- **Threads.** Virtual threads, which Java has since 21, call the library as the others do (tried with 10,000 of them).
- **To publish it** in a Maven repository, put three files in its folder `scoring/scoring/0.1.0/`: the jar as `scoring-0.1.0.jar`, the other one as
  `scoring-0.1.0-sources.jar`, and the pom, which is in the jar (`META-INF/maven/scoring/scoring/pom.xml`), as `scoring-0.1.0.pom`. The group is
  the package, and the version the one of project.pad. (Tried with coursier, the resolver that `frog add java` uses; not with Maven or Gradle.)
- **Several systems in one jar**: build it on each, then add the folder `native` of one to the other:
  `jar xf linux/scoring.jar scoring/native && jar uf scoring.jar scoring/native`.
- **What it cannot do.** A function that calls itself without end ends the whole program without a word, as in a native Froglet program; the other jar
  throws. Calls can be some 16,000 deep on a thread of Java's usual size, and 500,000 with `java -Xss64m`. A class of Java's own cannot implement an
  interface of the library.

The other way, a Froglet program uses a library written in Kotlin as one written in Java: `frog add java <group>:<artifact>`, then
`import java "pond.Frog"` ([java.md](java.md#java-libraries)).

### Go

`build/go/scoring/` is a Go module, with the library inside. From the folder of your own module:

```bash
go mod edit -replace example.com/scoring=/path/to/build/go/scoring
go get example.com/scoring
```

```go
import "example.com/scoring"

kim, err := scoring.NewCard("Kim")
if err != nil {
	return err
}
defer kim.Close()
points, err := kim.Add(scoring.Jump{Distance: 120, Height: 30, Clean: true})   // 360

_, err = kim.Add(scoring.Jump{Distance: -5})
var foul *scoring.Error
if errors.As(err, &foul) {
	fmt.Println(foul.Code)                                                     // FOUL
}
```

It asks for Go 1.18 or later (it was tried with 1.27, and calls nothing of Go's library that is newer than 1.18) and, as everything
that Go calls in C, for a C compiler. No other module is needed.

| Froglet | Go |
|---|---|
| `Int`, `Float`, `Float32`, `Int8`... | `int64`, `float64`, `float32`, `int8`... |
| `String`, `Bool`, `List<UInt8>` | `string`, `bool`, `[]byte` |
| `Int?`, `String?`, a record or an enum and `?` | a pointer, nil for null. A package that is given some has `Ptr` to make one: `club.Ptr(int64(3))` |
| `List<T>`, `List<T>?` | `[]T`; nil is an empty list, or null where null may be |
| `Map<K, V>`, `Set<T>` | `map[K]V`, `map[T]bool`. Entries cross in the order of their keys, not in Go's random one |
| a record | a struct |
| an enum `Medal` | a type with `MedalGold`, `MedalSilver`..., which prints its name |
| an enum that holds something | an interface, and a struct for each case, for `switch move := move.(type)` |
| a class | a struct behind a pointer: `NewCard`, methods, `Player()` and `SetPoints(3)` for its fields |
| a class that extends another | a struct that embeds it: give `&timed.Game` where a `*Game` is asked, and ask `game.AsTimed()` |
| an interface | an interface, which only objects of the library implement |
| `fun(A): B`, as a parameter | `func(A) (B, error)` |
| an `Error` thrown, an `Err` | the last result, a `*scoring.Error`: `errors.Is(err, &scoring.Error{Code: "FOUL"})` |

- **Every call gives an error**, but a property: `Player()` of a card that was closed panics, as a nil pointer does.
- **`Close()`** lets go of an object at once. Without it, Go's collector does, when it runs: it does not see the memory of the
  library, so close what is large.
- **Any goroutine may call.** One is in the library at a time, and the others wait as they do for a mutex, without a thread each.
- **A function given to the library** returns its error, which comes out as itself: `errors.Is(err, io.EOF)` holds. So does a
  panic. It must return: `runtime.Goexit`, which a test's `t.FailNow` calls, ends the program with a message, since the library would
  wait for ever. Nor may it wait for another goroutine that calls the library.
- **Default values** are not Go's: the comment of the function says them.
- **Speed**: a call takes 0.1 µs, one that takes and gives a short text 0.4 µs, one that is given 1,000 numbers 14 µs (Go 1.27, Apple M2).
- **To publish it**, give the module its own name, `go mod edit -module github.com/you/scoring`, which stays when you build again, commit
  its folder and tag it. For other systems, build there and put each `libscoring_<system>_<processor>.a` beside this one. `go mod vendor`
  keeps them.

### Swift

`build/swift/Scoring/` is a Swift package, with the library inside. From the folder of your own package:

```bash
swift package add-dependency --type path /path/to/build/swift/Scoring
swift package add-target-dependency Scoring Contest --package Scoring     # Contest: your target
```

Before Swift 6, write it in `Package.swift`: `.package(path: "/path/to/build/swift/Scoring")` in the `dependencies` of the package,
`"Scoring"` in those of the target.

```swift
import Scoring

let kim = try Card(player: "Kim")
print(try kim.add(jump: Jump(distance: 120, height: 30, clean: true)), "points for", kim.player)   // 360 points for Kim
do {
    try kim.add(jump: Jump(distance: -5, height: 0, clean: false))
} catch let foul as ScoringError where foul.code == "FOUL" {
    print(foul)
}
```

It asks for Swift 5.9 or later, on macOS; on Linux for 6.2, the first whose packages take a static library there. It was tried with 6.4
on macOS, with `swift build`. It has no unsafe flag, so that any package may depend on it.

| Froglet | Swift |
|---|---|
| `Int`, `Float`, `Float32`, `Int8`... | `Int`, `Double`, `Float`, `Int8`... |
| `T?`, `List<T>`, `Map<K, V>`, `Set<T>` | `T?`, `[T]`, `[K: V]`, `Set<T>` |
| a record | a struct, `Hashable` and `Sendable` |
| an enum, one that holds something | an enum: `.gold`, `.win("Kim")`, for `switch` |
| a class, one that extends another | a class, its subclass: `game as? Timed` |
| an interface | a protocol, which only objects of the library may be given as |
| `fun(A): B`, as a parameter | `(A) throws -> B`, after the call too: `try each(names: names) { $0.count }` |
| an `Error` thrown, an `Err` | `throws`, a `ScoringError` with its `code` |

- **Arguments have the names of the Froglet parameters**, `podium(cards: [lou, kim])`, and overloads and default values are Swift's own.
- **An object is let go of with its last use**, as every object of Swift, whatever thread that is on.
- **Any thread or task may call**; one is in the library at a time. What takes long blocks the thread of its task, as any function
  that is not `async`.
- **A function given to the library** runs on the thread that calls, so it may change what is around it. One that an object keeps is
  called by whoever uses that object: from several threads, make it safe for that. What it throws comes out as itself.
- **Speed**: a call takes 0.07 µs, one that takes and gives a short text 0.4 µs, one that is given 1,000 numbers 14 µs (Swift 6.4, in
  release, Apple M2).
- **To publish it**, commit the package to a repository and tag it. One package holds one processor of macOS, and one of Linux.

### Ruby

`build/ruby/scoring/` is a gem, with its types in RBS. Nothing is compiled when it is installed:

```bash
bundle add scoring --path build/ruby/scoring
```

Without Bundler: `cd build/ruby/scoring && gem build scoring.gemspec && gem install --local scoring-*.gem`.

```ruby
require "scoring"
include Scoring

kim, lou = Card.new("Kim"), Card.new("Lou")
puts "#{kim.add(Jump.new(distance: 120, height: 30, clean: true))} points for #{kim.player} #{kim.medal}"
puts "the best first: #{Scoring.podium([lou, kim]).join(", ")}"
begin
  lou.add(Jump.new(-5, 0, false))
rescue Scoring::Error => foul
  puts "#{foul.code}: #{foul.message}"
end
```

It asks for Ruby 2.6, the one of macOS, or later, and was tried with 2.6 and 4.0. It calls the library through Fiddle, which comes with
every Ruby. Since Ruby 3.5 Fiddle is a gem that Ruby installs with itself: the gemspec asks for it, so that Bundler finds it.

| Froglet | Ruby |
|---|---|
| `Int`, `Int8`..., `Float` | `Integer`, its range checked; `Float`, a parameter takes an `Integer` too |
| `Bool`, `String` | `true` and `false`, a `String` in UTF-8 |
| `T?` | `T`, or `nil` |
| `List<T>`, `Set<T>` | `Array`, `Set`; a parameter takes any `Enumerable` |
| `List<UInt8>` | a binary `String` |
| `Map<K, V>` | `Hash` |
| a record | a frozen object, as `Data` makes: `Jump.new(120, 30, true)` or by names, `with`, `to_h`, `==`, `case ... in` |
| an enum | a symbol, `:gold`; `Medal::GOLD` is it too, and `Medal::ALL` lists them |
| an enum that holds something | a class for each case: `Move::Run.new(2.5)`; one that holds nothing is a constant, `Move::Stop` |
| a class, an interface | a class, a module |
| `fun(A): B`, as the last parameter | a block, or anything that has `call` |
| an `Error` thrown, an `Err` | `Scoring::Error`, with its `code` |

- **Overloads** have a name each, with the types of their parameters: `area_float`, `Box.new_string_int`.
- **An object** is let go of after Ruby's collector took it. `image.release!` does it at once, for what is large. Two objects are `==`
  when they are one in the library.
- **A block may not be left** by `break`, `throw` or `return`: that is a `LocalJumpError`. Raise an error, which comes out as itself.
- **Threads** may all call; the others run while one is in the library. `Timeout` and `Thread#raise` wait for the end of a call, or stop
  the block that it runs. Where a fiber waits inside such a block, no other fiber of its thread may call the library (`FLET3108`).
  A Ractor other than the main one cannot use it.
- **Speed**: a call takes 4 µs, one that takes and gives a short text 7 µs, one that is given 1,000 numbers 100 µs (Ruby 4.0, Apple
  M2, busy with other work). For many small things, give the library one list.
- **To publish it**: `gem build scoring.gemspec`, then `gem push`. The gem is for one system (`arm64-darwin`, `x86_64-linux`): build it on each,
  RubyGems gives everybody theirs.

### PHP

`build/php/scoring/` is a Composer package. It is read by any program without Composer too:

```bash
composer config repositories.scoring path build/php/scoring
composer require scoring/scoring
```

```php
require 'build/php/scoring/autoload.php';      // with Composer: vendor/autoload.php

use Scoring\{Card, Jump, ScoringException};
use function Scoring\podium;

$kim = new Card('Kim');
echo $kim->add(new Jump(distance: 120, height: 30, clean: true)), " points for $kim->player {$kim->medal()?->name}\n";
echo 'the best first: ', implode(', ', podium([new Card('Lou'), $kim])), "\n";
try {
    $kim->add(new Jump(-5, 0, false));
} catch (ScoringException $foul) {
    echo $foul->getCode(), ': ', $foul->getMessage(), "\n";      // FOUL: A frog does not jump backwards.
}
```

It asks for PHP 8.1 or later (tried with 8.6), on 64 bits, with the extension FFI, which comes with PHP. (Composer was not on the machine
where this was tried: the packages were used through `autoload.php`, which does what Composer's does.)

**On a web server**, PHP keeps FFI from the pages (`ffi.enable = preload`). Have php.ini read the package when the server starts:

```ini
opcache.preload = /path/to/vendor/scoring/scoring/preload.php
```

A server that has a preload file of its own adds `require '.../scoring/preload.php';` to it. The other way is `ffi.enable = true`, which lets
every script of that server call C.

| Froglet | PHP |
|---|---|
| `Int`, `Float`, `Bool`, `String` | `int`, `float`, `bool`, `string` |
| `T?` | `?T` |
| `List<T>`, `Set<T>` | an array; a parameter takes any `iterable` |
| `List<UInt8>` | a `string` of bytes |
| `Map<K, V>` | an array. PHP makes the key `'12'` the number 12. For keys that an array cannot have, enums or records: an object for `foreach` and `$map[$key]`, and a parameter takes a generator |
| a record | a class whose properties are read only: names or places, `with(height: 40)`, `==` |
| an enum | an enum of PHP: `Medal::Gold` |
| an enum that holds something | a class for each case: `new Move\Run(2.5)`, `instanceof` |
| a class, an interface | a class, an interface; a field is a property, `$kim->points = 3` |
| `fun(A): B`, as a parameter | a `callable` |
| an `Error` thrown, an `Err` | a `ScoringException`, whose `getCode()` is the text `'FOUL'` |

- **The comments** have the types of lists and maps for PHPStan, Psalm and the editors (`list<string>`).
- **Overloads** have a name each, with the types of their parameters: `areaFloat`, `Box::newStringInt`. A name that PHP keeps gets a `_`.
- **An object** is let go of with its last use, and `===` finds the same one again in what the library gives.
- **From one request to the next**, the process keeps the library, and what its module's variables hold. The functions of PHP that it was
  given end with their request: a later call of one is the error `FLET3108`.
- **A function given to the library may throw, not `exit`.** PHP cannot leave the library in the middle: the request ends with a fatal error,
  and in that process the next ones get an error that says so, until it starts again.
- **Speed**: a call takes 1.2 µs, one that takes and gives a short text 2 µs, one that is given 1,000 numbers 50 µs (PHP 8.6, Apple M2,
  busy with other work). The first call of a request takes some 0.1 ms more.
- **For several systems**, put what each built in `src/Native_/`: `libscoring.dylib`, `libscoring.so`, `scoring.dll`.

### Lua

`build/lua/scoring.so` (`scoring.dll` on Windows) is a module for `require`, for Lua 5.1 to 5.5 and LuaJIT: one file for all of them. Put it
where Lua looks for modules, or tell Lua where it is:

```bash
LUA_CPATH="build/lua/?.so;;" lua main.lua
```

```lua
local scoring = require "scoring"

local kim, lou = scoring.Card.new("Kim"), scoring.Card.new("Lou")
print(kim:add({ distance = 120, height = 30, clean = true }) .. " points for " .. kim.player .. " " .. kim:medal())
print("the best first: " .. table.concat(scoring.podium({ lou, kim }), ", "))
local went, foul = pcall(lou.add, lou, { distance = -5, height = 0, clean = false })
if not went then print(foul.code .. ": " .. foul.message) end
```

It was tried with Lua 5.5 and with LuaJIT 2.1, whose functions are those of Lua 5.1. For 5.2, 5.3 and 5.4 it was written from their manuals.

| Froglet | Lua |
|---|---|
| `Int`, `Int8`... | an integer, its range checked |
| `Float`, `Bool`, `String`, `List<UInt8>` | a number, a boolean, a string, a string |
| `T?` | `T`, or `nil`. In a table, which holds no `nil`, null is `scoring.null` (the `null` of cjson) |
| `List<T>` | a table, `{ lou, kim }` |
| `Map<K, V>`, `Set<T>` | a table, `{ [value] = true }`; a parameter takes a list for a set too. Entries cross in the order of their keys |
| a record | a table with its names. `scoring.Jump { ... }` says at once when a name is wrong. What the library gives has `==` and `tostring` |
| an enum | a string, `"Gold"`; `scoring.Medal.Gold` is it too |
| an enum that holds something | a table with a `kind`: `scoring.Move.Run(2.5)` is `{ kind = "Run", value = 2.5 }` |
| a class | `scoring.Card.new(...)`, `card:add(...)`, `card.points = 3`; `scoring.Card.is(value)` |
| `fun(A): B`, as a parameter | a function |
| an `Error` thrown | an error whose value is a table: `code`, `message`, and `where` it was called |
| an `Err` of a `Result` | `nil`, then that table: `local n, wrong = scoring.parse(text)`, or `assert(scoring.parse(text))` |

- **Whole numbers are never rounded.** Lua 5.3 and later hold all of an `Int`. The numbers of LuaJIT, 5.1 and 5.2 hold 53 of its 64 bits: one that
  does not fit is an error.
- **An object** is let go of by Lua's collector, which does not see how much memory the library holds. For what is large, `local image <close> = ...`
  (Lua 5.4) does it at the end of the block. The same object of the library is the same value in Lua.
- **A function given to the library** runs in the state that gave it: called by another state, in another thread, it is the error `FLET3108`. It
  may raise an error, which comes out as itself; it may not `coroutine.yield`.
- **States and threads**: each `lua_State` that requires the module uses the one library of the process, one at a time. A program in C tried it with six
  threads and a state on each.
- **For an editor**, `build/lua/library/scoring.lua` has the types and the comments: add that folder to `workspace.library` of
  [lua-language-server](https://luals.github.io). There is a rockspec for LuaRocks (`luarocks make`); neither was on the machine to be tried.
- **Speed**: a call takes 0.15 µs, one that takes and gives a short text 0.6 µs, one that is given 1,000 numbers 45 µs (Apple M2, busy with other
  work); LuaJIT is no faster at calling C this way.

The other way round, Ruby, PHP and Lua make no library that Froglet could load. Run the script as a program instead:
`process.output("ruby", ["words.rb", "ada"])`, of [std.process](../../Bundled/std.process/README.md), gives what it prints.

### Zig

`build/zig/scoring/` is a Zig package, with the library inside. From the folder of your own project:

```bash
zig fetch --save /path/to/build/zig/scoring
```

and in its `build.zig`, for the program `exe`:

```zig
const scoring = b.dependency("scoring", .{ .target = target, .optimize = optimize });
exe.root_module.addImport("scoring", scoring.module("scoring"));
```

```zig
const scoring = @import("scoring");

const kim = try scoring.Card.init("Kim");
defer kim.deinit();
const points = try kim.add(.{ .distance = 120, .height = 30, .clean = true });   // 360

const podium = try scoring.podium(gpa, &.{ lou, kim });
defer podium.deinit();
for (podium.value) |name| std.debug.print("{s}\n", .{name});

if (kim.add(.{ .distance = -5, .height = 0, .clean = false })) |_| {} else |_| {
    const foul = scoring.lastError();
    std.debug.print("{s}: {s}\n", .{ foul.code, foul.message });                  // FOUL: A frog does not jump backwards.
}
```

It was tried with Zig 0.17, on macOS. Its `build.zig.zon` asks for 0.15.1 or later: it uses nothing that is known to be newer, but was not
run with 0.15 or 0.16.

| Froglet | Zig |
|---|---|
| `Int`, `Float`, `Float32`, `Int8`... | `i64`, `f64`, `f32`, `i8`... |
| `String`, `List<UInt8>` | `[]const u8` |
| `T?`, `List<T>` | `?T`, `[]const T` |
| `Map<K, V>`, `Set<T>` | `club.Map(K, V)`, `club.Set(T)`: the maps of Zig's library that keep their order (`std.array_hash_map`). A list of `KeyValue(K, V)` where Zig's maps do not take such a key, a `Float` for instance |
| a record | a struct; a field that may be null is so when it is left out |
| an enum, one that holds something | an enum; a `union(enum)`, for `switch` |
| a class | a struct: `Card.init`, methods, `points()` and `try setPoints(3)` for its fields |
| a class that extends another, an interface | what it has from there too, and `timed.asGame()`, `game.asTimed()`, `game.asNamed()` |
| `fun(A): B`, as a parameter | a context and a function that takes it first: `each(names, &sum, Sum.add)`, `{}` for none |
| an `Error` thrown, an `Err` | `error.ScoringError`; `scoring.lastError()` has its code and its message until the next call of the thread |

- **What needs memory asks for an allocator.** A text or a list of numbers is yours to free. Anything larger comes as `Owned`: its `value`, and
  a `deinit` that frees all of it.
- **An object has one `deinit` for each time a function gave it.** `retain` gives you one more: for an object of a list that you `deinit`,
  or one that a function of yours was given and keeps. An object used after its `deinit` is an error, never a crash; its properties, which
  have no error to give, stop the program with a message.
- **A function given to the library** may fail with any error, which comes out as itself: `error.NoName` stays that. `fail("CODE", "why")`
  gives one with a code and a message. What it is given is there until it returns; an object that it returns is the library's.
- **Any thread may call.** The library frees what it holds for a thread when that thread ends.
- **Default values** are not Zig's: the comment of the function says them.
- **To publish it**, commit the folder to a repository or put it in an archive, for `zig fetch --save <url>`. For other systems, build there and
  put each library beside this one: `lib/aarch64-macos/`, `lib/x86_64-linux/`.

### Nim

`build/nim/scoring/` is a nimble package, with the library inside: `nimble install build/nim/scoring`, or without installing it:

```bash
nim c -r --path:build/nim/scoring/src main.nim
```

```nim
import scoring

let
  kim = newCard("Kim")
  lou = newCard("Lou")
echo kim.add(Jump(distance: 120, height: 30, clean: true)), " points for ", kim.player   # 360 points for Kim
echo "the best first: ", podium(@[lou, kim])
try:
  lou.add(Jump(distance: -5))
except ScoringError as foul:
  echo foul.code, ": ", foul.msg                                                         # FOUL: A frog does not jump backwards.
```

It asks for Nim 2.0 or later, and was tried with 2.4, with `--mm:orc` and `--mm:refc`. As every Nim program, it needs a C compiler.

| Froglet | Nim |
|---|---|
| `Int`, `Float`, `Float32`, `Int8`... | `int`, `float`, `float32`, `int8`... |
| `T?` | `Option[T]`; an object is nil |
| `List<T>`, `List<UInt8>` | `seq[T]`, `seq[byte]` |
| `Map<K, V>`, `Set<T>` | `OrderedTable[K, V]`, which keeps the order of the entries as Froglet does; `HashSet[T]` |
| a record | an `object`, compared by what it holds |
| an enum | an enum: `Medal.gold` |
| an enum that holds something | an object with a `kind`, for `case`: `Ending.win("Kim")` has `winValue` |
| a class, one that extends another | a `ref object`, one of it: `game of Timed` |
| an interface | a `ref object` too, which a class that has it becomes by itself; `named.asTimed` is nil when it is none |
| `fun(A): B`, as a parameter | a `proc (a: A): B`, a closure too |
| an `Error` thrown, an `Err` | a `ScoringError`, with its `code` and its `msg` |

- **Overloads, default values and the names of arguments** are Nim's own: `greeting(times = 3)`.
- **An object is let go of** once nothing uses it; `kim.close()` does it at once (`letGo`, for a class with a `close` of its own). One object of
  the library is one of Nim's: `==`, `in` and sets find it again.
- **What a method answers may be left**, without `discard`.
- **Any thread may call**, but a function belongs to the thread that gave it: called from another, through an object that kept it, it is the
  error `FLET3108`, for closures are not safe elsewhere.
- **What a function of yours raises** comes out as itself from the call that was given it. From another call, `bell.press()` for a bell that
  keeps the function, it is a `ClubError` whose `parent` is what was raised.
- **With `--mm:refc`**, Nim lets go of the objects when its collector runs, and of none when a thread ends: `close` them there.
- **To publish it**, fill in `author` and `license` in `scoring.nimble`, which stays when you build again, and commit the folder. For other systems, build
  there and put each `scoring-<system>-<processor>.a` beside this one, in `src/scoring/private/`.

### Dart and Flutter

`build/dart/scoring/` is a package without dependencies, with the library inside. In your own project:

```bash
dart pub add 'scoring:{"path":"../build/dart/scoring"}'
```

```dart
import 'package:scoring/scoring.dart';

void main() {
  final kim = Card('Kim'), lou = Card('Lou');
  final points = kim.add(Jump(distance: 120, height: 30, clean: true));
  print('$points points for ${kim.player}');                               // 360 points for Kim
  lou.add(Jump(distance: 80, height: 5, clean: false));
  print('the best first: ${podium([lou, kim])}');                          // the best first: [Kim, Lou]
  try {
    lou.add(Jump(distance: -5, height: 0, clean: false));
  } on ScoringException catch (foul) {
    print('${foul.code}: ${foul.message}');                                // FOUL: A frog does not jump backwards.
  }
}
```

`dart run` finds the library by itself, and `dart build cli` puts it beside the program. It asks for Dart 3.10 or later, the first whose tools
do this for a package (`dart compile exe` does not), and was tried with 3.14.

| Froglet | Dart |
|---|---|
| `Int`, `Int8`..., `Float`, `Float32` | `int`, `double`; a number that its type does not hold is a `RangeError` |
| `T?` | `T?` |
| `List<T>`, `List<UInt8>` | `List<T>`, `Uint8List`; a parameter takes any `Iterable<T>`, any `List<int>` |
| `Map<K, V>`, `Set<T>` | `Map<K, V>`, `Set<T>`, in the same order |
| a record | a `final class` with a `const` constructor and `copyWith`, compared by what it holds, its lists too |
| an enum | an enum: `Medal.gold` |
| an enum that holds something | a `sealed class`, for `switch`: `Ending.win('Kim')` is an `EndingWin` |
| a class, one that extends another | a class, one that extends the other: `Card('Kim')`, `Game.blitz(5)`, `game is Timed` |
| an interface | a type that its classes implement |
| `fun(A): B`, as a parameter | `B Function(A)` |
| a default value | a parameter with a name: `greeting(times: 3)` |
| two functions of one name | the types that they take are in their names: `areaFloat(3)`, `areaFloatFloat(2, 5)` |
| an `Error` thrown, an `Err` | a `ScoringException`, with its `code` and its `message` |

- **A call returns when it is done.** Make a long one in an isolate, and the screen goes on: `await Isolate.run(() => podiumOf(names))`. Records, enums, lists
  and exceptions go from one isolate to another; an object of the library stays in its own.
- **An object is let go of** some time after its last use; `kim.dispose()` does it at once (`letGo`, for a class with a `dispose` of its own).
  Used after that, it is a `StateError`. One object of the library is one of Dart's for `==`, `contains` and sets.
- **What a function of yours throws** comes out of the call as itself, with its own stack. A function belongs to the isolate that gave it: called by
  another, or once that one has ended, it is the error `FLET3108`.
- **With Flutter**: it asks a package for its library in the same way since 3.38, but was not on the machine to be tried. Android and iOS need a
  library built for them, which frog does not make yet.
- **To publish it**, `pubspec.yaml` stays when you build again: fill it in, and commit the folder, for `dart pub add` with `git`. For other systems, build
  there and put each folder of `native/` beside this one.

The other way round, a Dart file is no library that Froglet could load: `dart compile` makes programs, JavaScript and WebAssembly. Run it as a program:
`process.output("./words", ["ada"])`, of [std.process](../../Bundled/std.process/README.md), gives what it prints.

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

- **Numbers are checked**: 300 is no `UInt8`, 1e300 is no `Float32`, and Froglet holds none above 9223372036854775807, not even as a `UInt64`.
- **Records, lists and maps are copied** each time they cross: changing the one you gave changes nothing in the library. **An
  object of a class is shared**: it stays in the library, and what you hold is a reference to it.
- **Objects are let go of by themselves**, when your language lets go of the reference. C# can do it earlier: `using`, or
  `Dispose()`.
- **Names follow the language**: `maxHeight` is `max_height` in Python, Rust and C++, `MaxHeight` in C#. A name that is a word
  of the language gets a `_` (`lambda_`), or what is usual there (`@class`, `r#type`). A library that is called as a module of
  Ruby's or Lua's own gets another name there: `json.flet` is `require "json_library"` in Ruby.
- **Two names that would be one there**, `max_height` and `maxHeight` in Python, or a field `value` and a method `setValue` in Rust: the second gets a number,
  `max_height2`, and the build says so (`FLETC1516`). Give one of them another name to choose yours. Go, Swift and Zig
  put a `_` after it and Nim and Dart a number, without a word.
- **Overloads** have a name each in Python, Ruby, PHP, Lua, Dart and Rust, with the types of their parameters: `area_float`,
  `area_float_float`. C# and C++ have overloads too.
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

## A module that calls other languages

A module that imports a C or a Rust file ([interop.md](interop.md)) makes a library like any other: the file is compiled into it. One that imports
[Python](python.md), [Java](java.md) or [C#](csharp.md) does too, and whoever uses its package needs that language on their machine: Python 3.9, a JVM, .NET 10.

## Another system, another processor

frog builds the native library for the machine it runs on. A package for several systems is the same package with the library of
each, built there. So far the packages were tried on macOS only.

| Language | Where each library goes |
|---|---|
| C# | `runtimes/<system>/native/`: `osx-arm64`, `linux-x64`, `win-x64` |
| JavaScript | `prebuilds/<system>-<processor>/`: `darwin-arm64`, `linux-x64`, `win32-x64` |
| Rust | `native/<target>/`: `aarch64-apple-darwin`, `x86_64-unknown-linux-gnu` |
| Go | beside the sources: `libscoring_darwin_arm64.a`, `libscoring_linux_amd64.a` |
| Zig | `lib/<processor>-<system>/`: `aarch64-macos`, `x86_64-linux` |
| Dart | `native/<system>-<processor>/`: `macos-arm64`, `linux-x64`, `windows-x64` |
| Nim | `src/scoring/private/`: `scoring-macosx-arm64.a`, `scoring-linux-amd64.a` |
| Swift | `ScoringNative.xcframework/` for macOS, `ScoringNative.artifactbundle/` for Linux |
| Python, Ruby | one package for each system: its folder holds one library |
| PHP | in `src/Native_/`, side by side: `libscoring.dylib`, `libscoring.so`, `scoring.dll` |
| Lua | one module for each system: `scoring.so`, `scoring.dll` |
| Java | in the jar, `scoring/native/<system>/` with its two files: `macos-arm64`, `linux-x86_64`, `windows-x86_64` |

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

A field that holds a function is written and not read: `var onRing: fun(Int): Void;` gives the class a method, `set_on_ring(...)` in Python, Rust and C++,
`setOnRing(...)` in JavaScript, Java and Swift, `SetOnRing(...)` in C# and Go.
