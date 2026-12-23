# Froglet and Java

| You want | You type | You get |
|---|---|---|
| a Froglet program that runs where Java is | `frog run --target jvm main.flet`, `frog build --target jvm main.flet` | `build/main.jar`, for `java -jar` |
| a Froglet module in a Java or Kotlin program | `frog build --lib --target jvm scoring.flet` | `build/scoring.jar`, a plain Java library |
| the same module, compiled for the machine | `frog build --lib --for java scoring.flet` | `build/java/scoring.jar`, which holds a native library: [libraries.md](libraries.md#java-and-kotlin) |
| Java in a Froglet program | `import Pond.{greet}` for the file `Pond.java`, `import java "java.time.LocalDate" as dates` | direct calls |

The jars of `--target jvm` hold class files and nothing native: one jar runs on every system. Building one takes no JDK, unless the program has
Java files of its own; running it takes a Java 17 or later, or 8 or later when it was built with `--java-release 8`. `Examples/Interop/java-jar` does all of this in
three short files.

To use Java code in a Froglet program, go to [Calling Java from a Froglet program](#calling-java-from-a-froglet-program).

This page is about `frog`, the one written in Froglet. The first frog, in C#, has a second engine and other options: they are
at the end, under "The first frog".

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

```text
$ frog add java com.google.guava:guava
```

adds a library of Maven Central to the project, named as Maven names it, with the libraries it needs. A program then imports its classes by
their names, and a `.java` file of the project uses them too:

```froglet
import java "com.google.common.base.Splitter"

print(Splitter.on_(",").trimResults().splitToList("a fly, a pond , a frog"));      // [a fly, a pond, a frog]
```

`frog doc java:com.google.guava:guava` lists the classes of a library. Each jar is pinned by its SHA-256 in `frog.lock`, goes inside the program, and
one whose content is another is refused (`FLET1396`). See [packages of other languages](foreign-packages.md).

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

## A program as a jar

```bash
frog run --target jvm main.flet -- one two     # builds a jar in frog's cache, then runs java -jar on it
frog build --target jvm main.flet              # writes build/main.jar (-o names another file)
java -jar build/main.jar one two
```

- The whole language is compiled: classes, records, enums, closures, collections, `Result`, `async`, workers (each is a Java
  thread), and the standard modules that read files, the environment and the command line.
- A failure that nothing catches is printed on stderr as `CODE: message`, after what the program printed, and the status is 2,
  as for a native program. `java -Dfroglet.trace=1 -jar …` prints the calls it came through too, with the lines of the `.flet`
  files. The Int that the function named by `--entry` returns is the status.
- A function that calls itself without end is `FLET5002`. The program runs on a thread with a stack of 256 MB, which holds a
  recursion a million deep.
- The same source gives the same jar, byte for byte.
- `frog run` finds Java in `JAVA_HOME`, then on `PATH`, then where installers put it (Homebrew, `/usr/lib/jvm`,
  `/Library/Java/JavaVirtualMachines`); it never starts the `/usr/bin/java` of a Mac, which may only ask to install one. Without
  any: `FLET1392`.

A file headed `target jvm` needs no option: `frog run main.flet` sees the header and builds the jar. A command that names
another target refuses such a file (`FLET4110`) instead of compiling nothing.

What a jar cannot hold is refused when it is built, with the function and the line, and no jar is written (`FLETJVM1001`): a
call of a C library (`extern "m"`), or of a C or Rust file imported as a module, and `std.json`, `std.http` and `std.trace`, which
the Java runtime does not have yet. A function that no code of the program reaches
is not in the way.

A module that the project grants no capability for is refused when compiling, as everywhere. What a grant narrows, the folder of
`capability fs-read "data"` or the variable of `capability env HOME`, is not checked when a jar runs; nor is it in a native
program. Froglet's own virtual machine checks it.

`sin`, `cos`, `tan`, `exp`, `log`, `atan2` and powers that are not whole may differ from a native program in the last digit, which
each C library rounds its own way. In a jar they give the same digits on every machine.

The elements of a `List<Float>` written with Ints, `[1, 2]`, are Floats when they are read, as in every place declared `Float`
(FROGLET_SPEC.md §5.1). A native program and Froglet's own virtual machine still keep them as Ints: `xs[0] / 2` is 0 there, 0.5
here.

## A module for Java programs

What follows is true of both jars of a module, the one of `--target jvm` and the one of `--for java`: they have the same classes, names and
signatures. [libraries.md](libraries.md#java-and-kotlin) says which one to take, and what Kotlin sees of them.

```bash
frog build --lib --target jvm scoring.flet                                  # build/scoring.jar and build/scoring-sources.jar
frog build --lib --target jvm --java-package com.acme.games scoring.flet    # in the package you choose
javac -cp build/scoring.jar Main.java
java -cp build/scoring.jar:. Main                                           # ; instead of : on Windows
```

`frog build --java scoring.flet` is the same command. What the file exports becomes Java:

```froglet
/// Where a dart landed: how far from the middle, in centimetres.
export record Dart { player: String, distance: Float }

/// What a dart is worth: 50 in the middle, 5 less for each 2 cm.
export fun points(dart: Dart): Int { … }

export class Board {
    readonly goal: Int;
    var points: Int = 0;
    init(goal: Int) { this.goal = goal; }
    fun add(dart: Dart, won: fun(Int): Void) { … }
}
```

```java
Dart dart = new Dart("ana", 1.5);
long points = Scoring.points(dart);          // 50
Board board = new Board(100);
board.add(dart, total -> System.out.println("won with " + total));
board.getPoints();                           // 50
dart.withDistance(9).getDistance();          // 9.0: a record never changes
```

- **Names.** The functions are static methods of one class, named after the file: `price_rules.flet` gives `PriceRules`
  (`PriceRulesLib` when the file exports a class of that name), in a package named after it too, `price_rules`. `--java-package`
  and `--class` choose others. A name that Java keeps for itself gets a `_`: `default_`, and `wait_()` for a method `wait()`.
- **For an editor.** The sources jar beside the library holds the signatures and the `///` comments as Javadoc; attached to it,
  an editor shows them. The parameters have their names in the class files too.
- **One version.** The runtime (`dev.froglet`) is in each jar. Several Froglet libraries go in one program, each with its own
  variables; build them with the same frog, so that they share one runtime.

### Types

| Froglet | Java |
|---|---|
| `Int`, `Int64` | `long` |
| `Int32` | `int` |
| `Int8`, `Int16`, `UInt8`, `UInt16`, `UInt32` | `long`, refused when it does not fit (`FLET2005`) |
| `Float`, `Float64` | `double` |
| `Float32` | `float` |
| `Bool` | `boolean` |
| `String` | `String`, never null |
| no result, `Void` | `void` |
| `T?` | the same type, or its box (`Long`, `Double`…), and null |
| `List<T>`, `Set<T>`, `Map<K, V>` | `java.util.List`, `Set`, `Map` of the boxes: a copy, each way |
| `List<UInt8>` | `byte[]`: a copy, each way |
| `fun(A): R`, at most four parameters | `java.util.function.Function`, `BiFunction`, `Supplier`, `Consumer`, `Predicate`…, or `Runnable`: a lambda, each way. From three on, `dev.froglet.Function3`, `Consumer3`… |
| an exported record | a final class: a constructor, `getX()`, `withX(value)`, `equals`, `hashCode`, `toString` |
| an exported class | a class: `new Counter(5)`; `init named(…)` is the static method `named`; `getX()`, and `setX(value)` for a `var` |
| an exported interface | an interface. Java gets objects of it, and cannot write one of its own |
| an exported enum | an enum, for `switch`, `Medal.values()` and `EnumMap` |
| one whose variants carry something | a final class: `Hit.Bullseye`, `Hit.Ring(3)`; `isRing()`, `getRing()`, `variant()` for a `switch` on its name |
| `Result<T, E>`, as a result | `T`; an `Err` is thrown |
| `Future<T>`, `async fun` | `T`: the call returns once the result is there |
| a parameter with a default | one more overload, without it |

A Froglet object is the Java object itself: the instance that `new Counter(5)` makes is the one the Froglet code changes, and
`==` in Java finds it again in a list that comes back. `equals` is Froglet's `==`: records compare their fields, and a List or a
Map in one is equal to itself only.

A type of another module of the program, which an export takes or gives, is offered as if it were exported.

Null is in the class files too, as the annotations `@NotNull` and `@Nullable` of JetBrains, which an editor and Kotlin read; nothing has to be
added to the program for them.

Anything else, a struct, a generic function, `Any`, a function of five parameters, an exported variable, is left out of the classes with a
warning that says which and why (`FLETJ1001`), and the rest is built. Two exports that Java could not tell apart are
`FLETJ1002`.

### Failures

```java
try {
    Scoring.points(new Dart("ana", -1));
} catch (FrogletException error) {                  // dev.froglet.FrogletException, a RuntimeException
    error.code();                                   // DISTANCE, the program's own code, or Froglet's: FLET2003 for an overflow
}
```

- null where Froglet takes none is a `NullPointerException` that names the parameter, before any Froglet code runs. A raw
  `List` that holds an Integer where Longs are declared is a `ClassCastException`.
- An exception of your lambda comes back to you as it was; a Froglet `catch` on the way can take it, with the name of its class
  as its code.
- When the library's top-level code fails, each call of the library says why.

### Threads

Calls may come from several threads. In a jar of `--target jvm`, Froglet code takes no lock: an object, or a variable of the module, that two threads
change is for the Java program to guard, as with any Java class. What an `async` function started and did not wait for goes on
when the same thread next calls an async function. The library of a jar of `--for java` does one thing at a time: a second thread waits, and
nothing has to be guarded. It has no `async` functions.

## Java in a jar

What [Calling Java from a Froglet program](#calling-java-from-a-froglet-program) says holds in a jar, and the same program prints
the same natively and as a jar:

```froglet
import Pond.{greet, Frog}                       // Pond.java, beside this file
import java "java.time.LocalDate" as dates

print(greet("ana"), Frog("bo").jump());
print(dates.of(2026, 12, 22).plusDays(10));     // 2027-01-01
```

Only the way differs. The calls are Java's own instructions, without JNI: `javac` compiles `Pond.java` when the program is built
(this takes a JDK), and its classes are in the jar beside the program's, with those of the
[Java libraries](#java-libraries) of project.pad: `java -jar` needs nothing else. A list that Java gets is a `java.util.ArrayList`.

A single static method needs no import:

```froglet
target jvm
include interop.jvm as jvm;

extern "java:java.lang.Math" fun max(a: Int, b: Int): Int
extern "java:java.lang.Integer" fun parse(text: String, radix: Int): Int as "parseInt(Ljava/lang/String;I)I"

print(max(3, 11), parse("ff", 16), jvm.property("app.mode", "dev"));
```

- `extern "java:<class>"` names a public static method. Without `as`, its Java types follow from Froglet's: `Int` is `long`,
  `Float` is `double`. With `as "name(descriptor)"`, they are the ones the descriptor says; an Int is narrowed to an `int`, a
  `short` or a `byte`, and a Float to a `float`.
- What the method throws is an Error a `catch` can take, whose code is the exception's class: `NumberFormatException`. A null
  where a `String` was promised is `FLET3105`.
- `interop.jvm` is what Java hands the program: `args()`, `property(name, fallback)` for `java -Dname=value`,
  `env(name, fallback)`, `version()`, `vendor()` and `maxMemory()`. It exists on this target only, and a package reaches it with
  the `env` capability.

## Java 8

`--java-release 8` writes class files of version 52, which call nothing newer, for a program and for a library. The tests check
the version of every class file of both jars, list the methods of Java that the program's classes call, and compile a Java
program against the library with `javac --release 8`. They have run on Java 25 and 27, not on a Java 8 yet.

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
`--target jvm`, [above](#a-program-as-a-jar): it makes the same calls [without JNI](#java-in-a-jar).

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
| an enum | an enum with the same names |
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

Names are Java's, with a `_` after one that is a word of Froglet (`match_`, `in_`). A field `name` is read by `name()` and written by
`setName(value)`.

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
- An interface with a type parameter that its class binds, `TextBox implements Box<String>`, is reached by a method: `box.asBox()`.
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

## Codes

| Code | When |
|---|---|
| FLETJVM1001 | something a jar cannot hold is called; nothing is written |
| FLETJVM1003 | a function, or the top-level code, is larger than a class file's method can be: 64 KB, some thousands of lines |
| FLETJ1001, FLETJ1002 | an export left out of a library's Java classes, with the reason |
| FLET1392 | no Java is found to run the program |
| FLET4110 | the file's header names another target than the command |
| FLET3105 | a Java method returned null where it promises a String |
| FLET3112 | an async function called from Java waits for something that nothing is left to complete |

`frog explain <code>` says more of each.

## The first frog

What follows is about `Tools/FrogCli`, the frog in C#, which is frozen. Its `frog build --java` writes Java sources, and has two
engines:

| Engine | What runs the Froglet code | Hot reload | Needs |
|---|---|---|---|
| `embedded` (default) | FletVm, the Froglet virtual machine, compiled natively and loaded through Java's FFM API | yes (dev option) | Java 22+, a native lib per OS, bundled in the jar |
| `jvm` | JVM bytecode compiled from the Froglet bytecode (`Tools/FletJvm`) | no (restart) | any Java 17+ (Java 8+ with `--java-release 8`), pure Java jar |

`frog build --java` writes the classes; `--engine embedded|jvm` picks what their bodies call.

### The generated API (stable contract)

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

#### Types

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

#### Errors

A Froglet failure (a `throw`, a runtime error such as FLET2003, an `Err`) throws
`dev.froglet.FrogletException extends RuntimeException`, whose `code()` is the Froglet code (`FLET2003`, the
program's own code) and whose message is the Froglet message.

#### Names

Java names are the Froglet names. A Froglet name that is a Java keyword gets a trailing `_` (`default_`).
Fields become `getX`/`setX` (`isX` is not used: `getX` for a Bool too, so a field rename never changes the prefix).

### The embedded engine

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

#### Hot reload (development)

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

#### Codes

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

### The JVM engine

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

#### Exported classes on the JVM engine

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

### A program on the JVM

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

#### The embedded engine in the jar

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

### Java from Froglet: `import java` and `extern "java:"`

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

### Java's parameters: `interop.jvm`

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
