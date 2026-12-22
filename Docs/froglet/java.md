# Froglet from Java

To use Java code in a Froglet program, go to [Calling Java from a Froglet program](#calling-java-from-a-froglet-program).

A Froglet library is used from Java through **generated Java classes**: a Java developer adds one dependency and
calls typed static methods and classes. Two engines run the same classes, and the Java source written against them
does not change when the engine does:

| Engine | What runs the Froglet code | Hot reload | Needs |
|---|---|---|---|
| `embedded` (default) | FletVm, the Froglet virtual machine, compiled natively and loaded through Java's FFM API | yes (dev option) | Java 22+, a native lib per OS, bundled in the jar |
| `jvm` | JVM bytecode compiled from the Froglet bytecode (`Tools/FletJvm`) | no (restart) | any Java 17+ (Java 8+ with `--java-release 8`), pure Java jar |

`frog build --java` writes the classes; `--engine embedded|jvm` picks what their bodies call.

## The generated API (stable contract)

Both engines generate exactly this public surface, so either can replace the other.

For a module `scoring.flet` built with `--package com.acme.scoring` (class name: the module's name in
UpperCamelCase, `--class` to choose another):

```java
package com.acme.scoring;

public final class Scoring {
    public static long score(long hits, long misses);      // export fun score(hits: Int, misses: Int): Int
    public static String banner(String name, long points); // export fun banner(name: String, points: Int): String
    public static dev.froglet.FrogletModule module();      // the engine's handle: reload, watch, engine name
}

public final class Counter {                               // export class Counter
    public Counter(long start);                            // init(start: Int)
    public static Counter fromText(String text);           // init fromText(text: String)  (a named constructor)
    public long bump(long by);                             // fun bump(by: Int): Int
    public static Counter zero();                          // static fun zero(): Counter
    public long getCount();  public void setCount(long v); // var count: Int (no setter for let/readonly)
}
```

### Types

| Froglet | Java parameter / result |
|---|---|
| `Int`, `Int64` | `long` |
| `Int32` | `int` |
| `Float`, `Float64` | `double` |
| `Float32` | `float` |
| `Bool` | `boolean` |
| `String` | `String` (never null) |
| `Void` / no return type | `void` |
| `T?` for a scalar `T` | the boxed type (`Long`, `Double`, `Boolean`, `Integer`, `Float`), null for null |
| `String?`, `C?` (an exported class) | the same Java type, null allowed |
| `List<T>` for any `T` above | `java.util.List<boxed T>`, copied across the boundary in both directions |
| an exported class | its generated class |
| `Result<T, E>` (return only) | `T`; `Err(e)` throws `FrogletException` with `e`'s code |

Anything else (maps, records, enums, closures, generics, async, `ref`) is **left out** of the generated classes with a
warning naming it (FLETJ1001), never generated wrong. Overloads get the Froglet name in Java too (Java overloads
on the Java types); two overloads that map to the same Java signature are a refusal (FLETJ1002).

### Errors

A Froglet failure (a `throw`, a runtime error such as FLET2003, an `Err`) throws
`dev.froglet.FrogletException extends RuntimeException`, whose `code()` is the Froglet code (`FLET2003`, the
program's own code) and whose message is the Froglet message.

### Names

Java names are the Froglet names. A Froglet name that is a Java keyword gets a trailing `_` (`default_`).
Fields become `getX`/`setX` (`isX` is not used: `getX` for a Bool too, so a field rename never changes the prefix).

## The embedded engine

- `Tools/FletVm/Embed.flet` is the embedding library: `load`, `reload`, `lookup`, arguments pushed one by one,
  `invoke`, typed results, handles for objects and lists. Its C ABI is the one of `frog build --lib`
  (Docs/froglet/c-abi.md), so any language that loads a C library can embed FletVm the same way; the Java runtime
  is its first user.
- The jar `dev.froglet:froglet-runtime` holds the Java runtime (`dev.froglet.*`) and FletVm built as a native library
  for each OS and architecture, under `dev/froglet/native/<os>-<arch>/`. The first call extracts the one for this
  machine to a cache folder (named by its hash, so two versions never clash) and loads it with FFM. Nothing to
  install, no `-Djava.library.path`. Java 22+ (FFM is final in 22); run with `--enable-native-access=ALL-UNNAMED`
  to silence the JDK's warning.
- The library's bytecode (`.fletbc`) is a resource next to the generated classes, so the library's jar is the
  generated classes plus one resource.
- Calls are serialised on one lock: FletVm's runtime is one per process.

### Hot reload (development)

```java
Scoring.module().watch(Path.of("build/java/resources/com/acme/scoring/Scoring.fletbc")); // reload when it changes
Scoring.module().reload(Path.of("build/java/resources/com/acme/scoring/Scoring.fletbc")); // reload now
```

or, without touching the code, `-Dfroglet.reload=build/java/resources/com/acme/scoring` (a folder holding
`Scoring.fletbc`, or the file itself): the module loads that file instead of its resource and watches it. Edit the
`.flet`, run `frog build --java` again, and the running program picks up the new `.fletbc`. Rebuild with `--java`,
not `--bytecode`: the classes' members are called through glue functions (`__flet_c_Counter_add`) that only `--java`
compiles in, named after the members so that a reload finds them again.

A reload swaps the module's code under the same Java classes and runs its top level again. A global whose name the
old code had and that held a Bool, an Int, a Float or a String of the same kind in both keeps its old value; any other
global starts over from its initialiser. An object created before the reload belongs to the old code: calling it
throws `FrogletException` with code `FLETJ2001`. A function the new code no longer has throws `FLETJ2002`. When the
new code cannot be read or its top level fails, the old code stays (`reload` throws; `watch` writes it to stderr).

### Codes

| Code | When |
|---|---|
| FLETJ1001 | `frog build --java`: an export left out of the Java classes (a type with no Java form, generic, async, extern) |
| FLETJ1002 | `frog build --java`: two exports with the same Java signature; the second is left out |
| FLETJ1003 | `frog build --java --engine jvm`: an export the jvm engine cannot run yet; or at run time, the bytecode resource is missing |
| FLETJ1004 | the file is not Froglet bytecode |
| FLETJ1005 | the module was unloaded |
| FLETJ2001 | an object made by code that was reloaded since |
| FLETJ2002 | the reloaded code no longer has this function |
| FLETJ2003 | wrong number of arguments (generated classes never do it) |
| FLETJ2004, FLETJ2005, FLETJ2006 | a handle released, of another kind, or a list index out of range (the runtime's own checks) |

## The JVM engine

`Tools/FletJvm` (written in Froglet, like `Tools/FletLlvm`) reads the `.fletbc` and writes JVM class files. Every
module function becomes a `public static` method of the implementation class `<package>.<Class>$Impl`
(`FLETJVM_CLASS`), with the JVM descriptor of the table above (`Int` → `J`, `Float` → `D`, `Bool` → `Z`, `String` →
`Ljava/lang/String;`, `Void` → `V`). The generated wrapper's bodies call those methods. Whatever FletJvm cannot compile
exactly is refused at compile time (FLETJVM codes), never emitted wrong; class files pass the JVM verifier.

```
frog build --java scalar.flet --java-package com.acme.scalar --class Scalar --engine jvm -o build/java
javac -cp froglet-runtime.jar -d bin build/java/src/com/acme/scalar/Scalar.java Main.java
java -cp bin:build/java/classes:froglet-runtime.jar Main
```

`--engine jvm` writes the wrapper sources under `src/` and the implementation class under
`classes/<package folders>/<Class>$Impl.class`; no native library and no `.fletbc` are shipped. frog runs FletJvm
itself: the binary `FROGLET_FLETJVM` names (a native build of `Tools/FletJvm/main.flet`, faster), or
else `Tools/FletJvm/main.flet` of the checkout frog was built from. Overloads keep FletJvm's names
(`area(Int,Int)` is `area$Int$Int`); the wrapper hides them. Loading the class runs the module's top-level code once.

### Exported classes on the JVM engine

An exported class `Counter` is the same public Java class `com.acme.scoring.Counter` on both engines (the API above).
FletJvm compiles the Froglet class itself to `<Class>$Impl$Counter` (Tools/FletJvm/DESIGN.md, "Class ABI"), and the
generated `Counter` **wraps** one instance of it: a `final <Class>$Impl$Counter impl$` field, package-private, where
the embedded engine's `Counter` holds a handle into FletVm. Every member calls, on that instance, the glue function
the embedded engine invokes for it (`__flet_c_Counter_add(self: Counter, points: Int)`, compiled by FletJvm as a
static method of `<Class>$Impl`):

| Froglet | Java (`Counter`) | Body, jvm engine |
|---|---|---|
| `init(name: String)` | `public Counter(String name)` | `this.impl$ = Scoring$Impl.__flet_c_Counter_new(name)` |
| `init fromScore(…)` | `public static Counter fromScore(…)` | the glue's result, wrapped |
| `fun add(points: Int): Int` | `public long add(long points)` | `Scoring$Impl.__flet_c_Counter_add(this.impl$, points)` |
| `static fun withPoints(…): Counter` | `public static Counter withPoints(…)` | the glue's result, wrapped |
| `var total: Int` | `getTotal()`, `setTotal(long)` | the getter's and setter's glue |
| an object parameter `c: Counter` | `Counter c` | `c.impl$` (`null` → `NullPointerException`, as embedded) |

Why a wrapper and not FletJvm's class itself, or a subclass of it: the Java type must be `com.acme.scoring.Counter`
on both engines, and the classes FletJvm writes are `final` and named after the implementation class; an object a
Froglet function makes (`withPoints`, a field, a result) is an instance of FletJvm's class, which no subclass can
turn into. Why the glue and not FletJvm's members directly: both engines then call the same list of Froglet functions
for the same Java members, with the same names, overloads (`add(Int)` and `add(Int, Int)` are two glue functions)
and failures, so a member that works on one engine runs the same Froglet code on the other. The JIT inlines the extra
static call.

As on the embedded engine, each object result is a new Java wrapper: compare objects through their fields or a
method, not with `==`. Failures are `FrogletException` with the virtual machine's codes (FLET2003, FLET2401, the
program's own); a `null` where the Java signature allows none throws `NullPointerException` before the call.

What `frog build --java --engine jvm` refuses before FletJvm runs (FLETJ1003): an export or a member whose
parameters or result are not Int, Float, Bool, String or an exported class (nullable or not): lists, nullable
scalars and Strings, `Int32` and `Float32`. What FletJvm itself cannot compile in the module (interfaces, abstract
methods, lists of objects, the text of an object, …: Tools/FletJvm/DESIGN.md) it refuses with FLETJVM1001, which frog
prints under "FletJvm did not compile the module"; nothing is written then. `--engine embedded` runs all of it.

`Tools/FrogJava/scripts/test-engines.sh` builds `sample/scalar.flet` (functions) and `sample/classes.flet` (exported
classes) for both engines, runs the same Java program on each (the jvm one under `-Xverify:all`) and checks both
print `sample/expected-scalar.txt` and `sample/expected-classes.txt`.

## A program on the JVM

A Froglet program can be the Java program itself, with no Java written by hand:

```bash
frog run --target jvm main.flet [-- arguments]          # builds the jar, then runs java -jar on it
frog build --target jvm main.flet -o build/hello.jar    # writes the jar
java -jar build/hello.jar                               # Java 17+ (Java 8+ with --java-release 8)
```

The program is the jvm target's (`@target(jvm)` variants, `when target` jvm arms, FROGLET_SPEC.md §15.4.16),
compiled to class files by Tools/FletJvm. The jar holds them, the runtime's core (`dev.froglet`, compiled once from
Tools/FrogJava with the JDK's `javac`, then cached) and a manifest whose `Main-Class` is `dev.froglet.jvm.Launcher`
and whose `Froglet-Main` names the program's class. Loading that class runs the top-level code. A Froglet failure
prints `error CODE: message` on stderr and exits with status 2, as `frog run` does. What FletJvm cannot compile yet
is refused at build time (FLETJVM1001), never run wrongly. Example: `Examples/FrogletJava/program`.

### The embedded engine in the jar

`--engine embedded` puts FletVm itself in the jar instead of class files: the program runs as `frog run` runs it,
with everything the language has (what FletJvm still refuses included), on Java 22 or newer (FFM).

```bash
frog run --target jvm --engine embedded main.flet                         # builds the jar, then java -jar
frog build --target jvm --engine embedded main.flet -o build/hello.jar   # writes the jar
java -jar build/hello.jar                                                 # Java 22+, no flag, no class path
```

The jar holds the program's bytecode (`froglet/app/<name>.fletbc`, named by the manifest's `Froglet-Program`), the
runtime with its FFM engine and FletVm's embedding library (Tools/FletVm/Embed.flet as a shared C library, with the
libraries it loads) under `dev/froglet/native/<os>-<arch>/`, which the runtime copies once to
`~/.froglet/native/<os>-<arch>-<hash>/` and loads. `Main-Class` is `dev.froglet.embed.ProgramLauncher`, and
`Enable-Native-Access: ALL-UNNAMED` spares `java` its `--enable-native-access` flag. A Froglet failure prints
`error CODE: message` on stderr after the program's own output and exits with status 2.

- **Which program.** The one FletVm runs for `frog run`: `when target` takes its `_` arm, `@target(jvm)` variants are
  not selected and `interop.jvm` is not there (it needs a JVM-side body). FletVm gives a program no arguments
  (Tools/FletVm/GAPS.md §2): what follows the jar on `java`'s command line is ignored.
- **Which native library.** By default this machine's platform only: frog builds Embed.flet from its own checkout with
  clang once (about a minute), keyed by FletVm's sources and frog's build, and keeps it in its temp folder
  (`froglet-fletvm-embed-<os>-<arch>-<hash>`). `--embed-native <dir>` (or `FROGLET_EMBED_NATIVE`) takes libraries
  built elsewhere: a folder holding `fletvm_embed.dll` / `libfletvm_embed.so` / `libfletvm_embed.dylib` for this
  platform, and/or `<os>-<arch>` subfolders (`windows-x86_64`, `linux-x86_64`, `macos-aarch64`…), one per platform,
  each built there with `frog build --lib Tools/FletVm/Embed.flet --shared --name fletvm_embed -o <dir>`. A jar run
  on a platform it does not carry says so (`UnsatisfiedLinkError`, naming the platform).
- `--java-release` is 22 with this engine (the default); 8 and 17 are the jvm engine's.

## Calling Java from a Froglet program

A Java file beside the program is a module. There is no binding to write, no option and no project file:

```java
// Words.java
import java.util.List;

public class Words {
    /** A greeting. */
    public static String greet(String name) { return "hello " + name; }

    public static int longest(List<String> words) {
        return words.stream().mapToInt(String::length).max().orElse(0);
    }
}
```

```froglet
// main.flet
import Words.{greet, longest}

print(greet("frog"));                      // hello frog
print(longest(["a", "pond", "fly"]));      // 4
```

`frog run main.flet` compiles `Words.java` with the JDK of the machine and puts its classes in the program. Java starts at the
first call, in the same process. A program that makes no call never starts it. `Examples/Interop/java` is a program of twenty
lines with a record, an object, a function given to Java and an exception.

`frog check` and the editor start no Java: frog reads the Java file itself, so a wrong name or a wrong type is an error at its
place in the `.flet` file before anything is compiled.

This section is about programs that `frog run` and `frog build` make for the machine. A program made for the JVM itself is
`--target jvm`, further down.

### What an import names

| Write | It names |
|---|---|
| `import Words.{greet}` | `Words.java` beside the file. The public static methods and constants of the class `Words` are the module's functions and constants; its public classes, records, enums and interfaces are the module's types |
| `import com.acme.shop.Cart.{Cart}` | `com/acme/shop/Cart.java`: a file in the folders of its package |
| `import java "java.util.UUID"` | the class `UUID` of the JDK |
| `import java "java.lang.Math" as math` | a class that has no objects is a module: `math.max(3, 4)` |
| `import java "com.google.gson.Gson"` | a class of a library: [Libraries](#java-libraries) |

A Java file may use the other Java files of the project: only those the program names have an import. When two modules give the
same class, it is one type.

A class that has objects and static methods, `Cart` in `Cart.java`, has them both ways: `Cart.of(book)` as in Java, and `of(book)` as
a function of the module.

### Types

| Java | Froglet |
|---|---|
| `boolean` | `Bool` |
| `byte`, `short`, `int`, `long` | `Int`. A number that does not fit is an error, never cut |
| `float`, `double` | `Float` |
| `char` | `String`, of one character |
| `String`, `CharSequence`, `char[]` | `String` |
| `Integer`, `Double`, `Boolean`... | what the primitive is |
| `T[]`, `List<T>`, `Collection<T>`, `Iterable<T>` | `List<T>` |
| `Set<T>`, `Map<K, V>` | `Set<T>`, `Map<K, V>` |
| `Optional<T>`, `@Nullable T` | `T?` |
| a record | a record with the same fields |
| an enum | an enum with the same names; one of a library that has methods is a class, `ChronoUnit.DAYS().between(a, b)` |
| a class, an interface | a class, an interface, with the public methods and fields |
| an interface that a function can stand for: `Function`, `Predicate`, `Runnable`, `Comparator`, or one of yours | a function |
| `Object`, a type parameter | `Any`: numbers, texts, lists, and the types of the program's Java modules |

- **Lists, sets, maps, arrays and records are copied.** When Java changes a list or an array that it was given, the Froglet list has the
  change after the call: `Collections.sort(words)` sorts yours. A set or a map does not.
- **The last argument of a method with `...`** is a list, which may be left out: `format("%d of %d", [1, 2])`.
- **Type parameters**: a static method of a file's class keeps them, `first<T>(List<T>): T`. The methods of a class have `Any` in their place.

### Null

Java does not say which references may be null, so Froglet believes the declaration: a `String` result is a `String`. When null comes
anyway, the call throws the Error `FLET3111`, which names the method. Write `@Nullable` before the type, of any package, or give an
`Optional`, and the Froglet type is `String?`:

```java
public static @Nullable String find(String word) { ... }     // find(word: String): String?
```

An argument is held to the same rule: null is refused by the compiler where the parameter is no `@Nullable`.

### Names

Names are Java's, with a `_` after one that is a word of Froglet (`in_`). A field `name` is read by `name()` and written by
`setName(value)`. A constant that is a number, a text or a Bool is a constant: `Frog.LEGS`. Any other, `Locale.FRANCE()`, is read by a
function, and so is a negative number in a class, `Integer.MIN_VALUE()`.

Java often has several methods of one name. Froglet has them too when their types are apart: `print(text: String)` and `print(flag: Bool)`.
For those it would confuse:

- `max(int, int)` and `max(long, long)` are both `max(Int, Int)`: there is one `max`, the `long` one, which loses nothing.
- `max(long, long)` and `max(double, double)` differ only by the kind of number: the one with more whole numbers keeps the name, and the
  other says its types, `maxFloat`.
- a method that takes `Object` beside others is named `printAny`.

The doc comment of a method that has another name says which one of Java it is.

### Objects

```froglet
import java "java.lang.StringBuilder";

StringBuilder text = StringBuilder("frog");
text.append(" and ").append(42);
print(text);                               // frog and 42
```

- An object is held until its last use in Froglet is gone, then it is Java's garbage collector's. `print`, `==` and a `Set` ask Java's
  `toString`, `equals` and `hashCode`.
- `dispose()` lets it go at once. On an object that is `AutoCloseable`, it closes it; without that call, it is never closed.
- **Classes made from others** are so in Froglet: `Ring extends Circle`, `Circle : Shape`. What Java gives as a `Shape` is a `Circle` when it is one: `if (shape is Circle
  circle)`.
- A method that overrides another one has the type of the first one: `frog.moved(1.0)` is a `Moving` when the interface says so, even if the class
  `Frog` says `Frog`; `as Frog` gives it back.
- An interface with a type parameter that its class binds, `TextBox implements Box<String>`, is reached by a method: `box.asBox()`. So is the
  second of two interfaces whose methods of one name differ.
- A class written in Froglet is no object of Java, even with the methods of its interface: give Java functions instead.

### Functions given to Java

```froglet
import java "java.util.Collections" as collections;

List<String> words = ["pond", "a", "frog"];
collections.sort(words, fun(a, b) => a.length - b.length);
```

A function that Java keeps, a listener, lives as long as Java holds it. Java calls it on the thread that gave it, and on no other: from a
thread of its own, the call throws `FLET3108` there.

### Errors

An exception that leaves a Java method is an Error of Froglet: its code is the simple name of its class, its message is the exception's.

```java
public static String readAll(String path) throws IOException { return Files.readString(Path.of(path)); }
```

```froglet
try {
    readAll("missing.txt");
} catch (e) {
    print("${e.code}: ${e.message}");      // NoSuchFileException: missing.txt
}
```

When nothing catches it, the program ends with it and says which line of the Java file, or of a library, it comes from.

An Error thrown by a Froglet function that Java called goes through Java as an exception, and comes back as the same Error if Java lets it
pass.

### Java libraries

A library is named as Maven names it, with one version, in project.pad:

```
dependency maven:com.google.code.gson:gson 2.11.0
```

or, in the block form, `dependencies { "maven:com.google.code.gson:gson" = "2.11.0" }`. Then:

1. `frog install` downloads the jar from Maven Central into `~/.frog/maven`, and writes its SHA-256 in `frog.lock`. It is the only command that uses
   the network. `FROG_MAVEN_REPOSITORY` names another repository, a mirror or a `file:` folder.
2. `frog build` and `frog run` put the jar in the program, and refuse one whose content is not what `frog.lock` says (`FLET1396`).

A library that needs others is refused until project.pad names them too: the message is the lines to add. Commit `frog.lock`, so that every machine builds the
same program.

### Where it runs

- **Building** takes a JDK: `JAVA_HOME`, the `javac` of `PATH`, then the folders where JDKs are installed (Homebrew, `/Library/Java`, `/usr/lib/jvm`, SDKMAN). When
  `JAVA_HOME` is set, no other is taken.
- **Running** takes a Java, which the program looks for in the same places, starting with the JDK that built it. It holds its classes and its libraries: it runs from any folder.
  With no Java, the first call throws `FLET3110`, which says where it looked.
- The program needs a Java at least as recent as the JDK that built it. `--java-release 17` builds for Java 17 and later, down to 8, and refuses what the JDK of that version does
  not have.
- Java shares the process: `System.exit` ends the program. Its shutdown hooks do not run when a Froglet program ends.

### What it costs

On an Apple M2 that was busy with other work, with Java 27: the first call, which starts Java, took 0.09 to 0.15 s. After it, a call of
`add(int, int)` took 0.3 µs, a method of an object 0.8 µs, a text of 30 characters both ways 1.6 µs, a list of ten numbers 1.8 µs, a record both
ways 1.8 µs, a call of a Froglet function by Java 1 µs, an exception 3 µs. The classes of a library that a program names are compiled once; `frog`
follows a class to those its methods name, and to theirs, up to sixty.

## Java from Froglet: `import java` and `extern "java:"`

A jvm program calls Java's static methods directly: the class files FletJvm writes call them with `invokestatic`,
with no glue and no reflection.

```froglet
target jvm
interop java

import java "java.lang.Math" as math         // every public static method whose types cross
import java "java.lang.Integer"

extern "java:java.lang.Integer" fun parse(text: String, radix: Int): Int as "parseInt(Ljava/lang/String;I)I"

print("${math.max(3, 11)} ${math.absFloat(-1.5)} ${Integer.toHexString(255)} ${parse("ff", 16)}")
```

- **Switches.** `interop java` in project.pad (Java is off without it) and as the file's header. The file needs
  `target jvm` too (`FLET4130` otherwise): only the jvm target runs Java, and other targets drop the file.
- **Where the types come from.** `java/<class>.fleti` in the project when present, otherwise the JDK's `javap`
  (`JAVA_HOME`, then `PATH`), cached in the temp folder by JDK and class. `frog java stubs java.lang.Math` writes the
  `.fleti` once, to commit it, read it and build without a JDK's `javap`.
- **What crosses**: `Bool`, `Int`, `Float`, `String` (and `Int32`, `Float32`). Java's `int`, `short`, `byte` take an
  `Int`, narrowed at the call; `float` takes a `Float`. Methods with other types (arrays, objects) are left out.
- **Overloads.** Java's `max(int,int)` and `max(long,long)` are both `max(Int, Int)`: the wider one is kept. Java's
  `abs(long)` and `abs(double)` would differ only in numeric types, which Froglet refuses (`FLET1442`): the one
  with more `Int`s keeps `abs`, the other is `absFloat`.
- **`extern "java:<class>"`** by hand: `as "name(descriptor)"` picks the method and its JVM descriptor when it
  differs from the extern's own types (`Int` is `J`, `Float` is `D`). A wrong descriptor is `FLET1853`.
- **Not yet**: instance methods and objects, arrays, a `null` String result, and Java from the embedded engine or
  the native backends (the extern is refused there, never run wrongly).

The example in `Examples/FrogletJava/java-import` includes a small interface for each class. Its
`check.ps1` runs the example for Java 8 and 17 class targets. Both Math and Integer expose max.
The first accepts 64-bit integers. The second narrows to 32 bits. With 4294967297 and 2 as inputs
the results are 4294967297 and 2 respectively. The host JDK can generate the full interfaces in a
fresh project without these files.

```powershell
cd Examples/FrogletJava/java-import
frog run --target jvm main.flet                       # max = 11, abs float = 1.5, hex = ff, parsed = 255 ...
frog build --target jvm main.flet -o build/tour.jar
java -jar build/tour.jar
frog java stubs java.lang.Math -o build/Math.fleti    # inspect the full interface separately
```

## Java's parameters: `interop.jvm`

A jvm program reads what the Java side hands it through the native module `interop.jvm`, which exists on the jvm
target only (from a `target jvm` file, an `@target(jvm)` variant or a `when target` jvm arm):

```froglet
target jvm
include interop.jvm as jvm;

export fun mode(): String { return jvm.property("app.mode", "dev"); }   // java -Dapp.mode=prod -jar app.jar
export fun arguments(): List<String> { return jvm.args(); }             // java -jar app.jar one two
```

`args()`, `property(name, fallback)`, `env(name, fallback)`, `version()`, `vendor()` and `maxMemory()` are the
static methods of `dev.froglet.jvm.JvmHost`. Example: `Examples/FrogletJava/params`
(`frog run --target jvm main.flet -- one two`, or `java -Dapp.mode=prod -jar params.jar one two`).
