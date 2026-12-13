# Froglet from Java: runnable examples

Five examples, each with the commands that run it. They need `frog` on the `PATH`, a JDK 22 or newer (`javac`,
`java`) and, for the embedded engine only, clang (it builds FletVm's native library once, about a minute).
Every command below is run from the repository's root in Git Bash (Windows) or a shell (Linux, macOS).
On Windows the class path separator is `;` instead of `:`.

The contract behind them is `Docs/froglet/java.md`; the target axis is `FROGLET_SPEC.md` §15.4.16.

## Runnable jars, in one command

`build-jars.sh` builds frog, FletVm's native library and the runtime, then eight jars that each hold everything
(`java -jar` is enough, no class path, no flag). From PowerShell on Windows, in the repository's root:

```powershell
& "C:\Program Files\Git\bin\bash.exe" Examples/FrogletJava/build-jars.sh C:/lf-build/frogjava-demo
java -jar C:\lf-build\frogjava-demo\scalar-jvm.jar        # FletJvm class files: Java 17+
java -jar C:\lf-build\frogjava-demo\scalar-embedded.jar   # FletVm through FFM: Java 22+
java -jar C:\lf-build\frogjava-demo\classes-jvm.jar       # exported classes as class files
java -jar C:\lf-build\frogjava-demo\classes-embedded.jar  # the same classes on FletVm
java -jar C:\lf-build\frogjava-demo\greet-jvm.jar         # Hello Ada, from the JVM, as class files / 4
java -jar C:\lf-build\frogjava-demo\greet-embedded.jar    # Hello Ada, from FletVm / 8
java -jar C:\lf-build\frogjava-demo\program-jvm.jar       # a Froglet program as the Java program: Hello from the JVM
java -jar C:\lf-build\frogjava-demo\program-embedded.jar  # the same program on FletVm inside the jar: Hello from FletVm
```

Both `scalar` jars print the same nine lines (`score 460` … `sums 166167000`), both `classes` jars the same twenty
(`add 7 21` … `sums 1000000`).

## 0. A Froglet program that is the Java program (`program/`)

No Java to write: `frog` compiles the program for the jvm target and packs it in a jar that `java -jar` runs.
From PowerShell (`frog` here is this checkout's: `dotnet Tools\FrogCli\bin\Release\net10.0\frog.dll`):

```powershell
cd Examples\FrogletJava\program
frog run --target jvm main.flet
#   Hello from the JVM
#   fib(30) = 832040
frog build --target jvm main.flet -o build\hello.jar
java -jar build\hello.jar
frog run main.flet
#   Hello from FletVm   (the same file on Froglet's own VM)
```

The same program with FletVm itself inside the jar (`--engine embedded`, Java 22+): it runs what `frog run` runs, so
its `when target` takes the `_` arm. The first build also builds FletVm's native library with clang (about a minute)
and keeps it; later builds take a second.

```powershell
cd Examples\FrogletJava\program
frog run --target jvm --engine embedded main.flet
#   Hello from FletVm
#   fib(30) = 832040
frog build --target jvm --engine embedded main.flet -o build\hello-embedded.jar
java -jar build\hello-embedded.jar
```

## 1. A Froglet library in a Java program, embedded engine (FletVm through FFM)

`Tools/FrogJava/sample/scoring.flet` has functions and a class; `java/demo/Main.java` calls them as plain Java.

```froglet
/// Ten points a hit, three off a miss.
export fun score(hits: Int, misses: Int): Int {
    calls += 1;
    return hits * 10 - misses * 3;
}

export class Counter {
    ...
    init(name: String) { ... }
    fun add(points: Int): Int { ... }
    static fun withPoints(name: String, points: Int): Counter { ... }
}
```

```java
System.out.println("score " + Scoring.score(7, 2));       // score 64
Counter ada = new Counter("Ada");
Counter linus = Counter.withPoints("Linus", 42);
```

Run it, with the check against `sample/expected.txt`:

```bash
bash Tools/FrogJava/scripts/test.sh build/frogjava-test
```

Or by hand:

```bash
bash Tools/FrogJava/scripts/build-native.sh  build/native
bash Tools/FrogJava/scripts/build-runtime.sh build/runtime build/native
frog build --java Tools/FrogJava/sample/scoring.flet --java-package com.acme.scoring --class Scoring -o build/java
javac --release 22 -cp build/runtime/froglet-runtime.jar -d build/java/bin \
    $(find build/java/src -name '*.java') Tools/FrogJava/sample/java/demo/Main.java
cp -r build/java/resources/. build/java/bin/
java --enable-native-access=ALL-UNNAMED -cp build/java/bin:build/runtime/froglet-runtime.jar demo.Main
```

Hot reload: add `-Dfroglet.reload=build/java/resources/com/acme/scoring` to the `java` line, edit `scoring.flet`,
and run the `frog build --java` line again; the running program picks up the new code.

## 2. The same Java program on the JVM engine (FletJvm class files, no native code)

`Tools/FrogJava/sample/scalar.flet` is built twice, once per engine; the Java program does not change.

```bash
bash Tools/FrogJava/scripts/test-engines.sh build/engines
```

It prints `frogjava: scalar on engine embedded prints the 9 expected lines`, the same for `jvm`, then the same two
lines for `classes` (section 3). The jvm build by hand:

```bash
bash Tools/FrogJava/scripts/build-runtime.sh build/runtime
frog build --java Tools/FrogJava/sample/scalar.flet --java-package com.acme.scalar --class Scalar --engine jvm -o build/jvm
javac --release 22 -cp build/runtime/froglet-runtime.jar:build/jvm/classes -d build/jvm/bin \
    $(find build/jvm/src -name '*.java') Tools/FrogJava/sample/java/scalar/Main.java
java -Xverify:all -cp build/jvm/bin:build/runtime/froglet-runtime.jar:build/jvm/classes scalar.Main
```

What FletJvm compiles today (scalars, strings, lists, try/catch) and what it refuses is in `Tools/FletJvm/DESIGN.md`.
Its own kernels against the virtual machine:

```bash
bash Tools/FletJvm/scripts/run-kernels.sh build/fletjvm-kernels
```

## 3. Exported classes on both engines

`Tools/FrogJava/sample/classes.flet` exports two classes, `Counter` and `Team`, and functions that take and return
them. `Tools/FrogJava/sample/java/classes/Main.java` uses them as plain Java classes; the same source compiles and
prints the same lines (`Tools/FrogJava/sample/expected-classes.txt`) on both engines.

```froglet
export class Counter {
    readonly name: String = "";                      // getName() only
    var total: Int = 0;                              // getTotal(), setTotal(long)
    init(name: String) { ... }                       // new Counter("Ada")
    init fromScore(name: String, total: Int) { ... } // Counter.fromScore("Grace", 12)
    fun add(points: Int): Int { ... }                // ada.add(7)
    fun add(first: Int, second: Int): Int { ... }    // ada.add(5, 9)
    fun leader(other: Counter?): Counter { ... }     // ada.leader(null)
    fun foul() { throw Error("JUMP_FOUL", "..."); }  // FrogletException, code() "JUMP_FOUL"
    static fun withPoints(name: String, points: Int): Counter { ... }
}

export class Team {
    var captain: Counter? = null;                    // getCaptain(), setCaptain(Counter)
    ...
}

export fun better(a: Counter, b: Counter): Counter { ... }
export fun named(name: String, a: Counter, b: Counter): Counter? { ... }
```

```java
Counter ada = new Counter("Ada");
System.out.println("add " + ada.add(7) + " " + ada.add(5, 9));   // add 7 21
Counter grace = Counter.fromScore("Grace", 12);
Team team = new Team("Frogs");
team.setCaptain(grace);
System.out.println(team.describe());                             // Frogs led by Grace
```

Both engines, with the check (the jvm one runs under `-Xverify:all`):

```bash
bash Tools/FrogJava/scripts/test-engines.sh build/engines
#   frogjava: classes on engine embedded prints the 20 expected lines
#   frogjava: classes on engine jvm prints the 20 expected lines
```

The jvm engine by hand (no native library; `Classes$Impl$Counter.class` is FletJvm's class, which the generated
`Counter` wraps, Docs/froglet/java.md "Exported classes on the JVM engine"):

```bash
bash Tools/FrogJava/scripts/build-runtime.sh build/runtime
frog build --java Tools/FrogJava/sample/classes.flet --java-package com.acme.classes --class Classes --engine jvm -o build/classes-jvm
javac --release 22 -cp build/runtime/froglet-runtime.jar:build/classes-jvm/classes -d build/classes-jvm/bin \
    $(find build/classes-jvm/src -name '*.java') Tools/FrogJava/sample/java/classes/Main.java
java -Xverify:all -cp build/classes-jvm/bin:build/runtime/froglet-runtime.jar:build/classes-jvm/classes classes.Main
```

The embedded engine by hand, with the same `Main.java`:

```bash
bash Tools/FrogJava/scripts/build-native.sh  build/native
bash Tools/FrogJava/scripts/build-runtime.sh build/runtime build/native
frog build --java Tools/FrogJava/sample/classes.flet --java-package com.acme.classes --class Classes -o build/classes-embedded
javac --release 22 -cp build/runtime/froglet-runtime.jar -d build/classes-embedded/bin \
    $(find build/classes-embedded/src -name '*.java') Tools/FrogJava/sample/java/classes/Main.java
cp -r build/classes-embedded/resources/. build/classes-embedded/bin/
java --enable-native-access=ALL-UNNAMED -cp build/classes-embedded/bin:build/runtime/froglet-runtime.jar classes.Main
```

What the jvm engine still refuses: lists (of anything) and nullable scalars or Strings in an export's signature
(FLETJ1003, before FletJvm runs), and in the module itself what FletJvm cannot compile yet, such as a store into a
static field, interfaces, lists of objects or the text of an object (FLETJVM1001). `sample/scoring.flet`, with its
`best(counters: List<Counter>)`, is one: it stays on the embedded engine.

## 4. Code per target: `@target`, `when target`, `abstract fun` (`targets/`)

`targets/project.pad` lists `targets vm native jvm`, so every compilation checks the jvm program too.
`targets/greet.flet`:

```froglet
abstract fun engineName(): String          // every listed target must implement it (FLET4122 otherwise)

@target(jvm)
fun engineName(): String { return "the JVM, as class files" }

@target(native)
fun engineName(): String { return "FletVm" }

export fun batch(): Int {
    return when target {
        jvm => 4
        native, web => 8
    };
}
```

`@target` and `@platform` combine on one declaration (`@target(native) @platform(android)` is the native Android
program only), and a file that starts with `target jvm` is in the jvm program only.

Run all three programs (frog run, then Java on each engine):

```bash
bash Examples/FrogletJava/targets/run.sh build/targets
```

Or one at a time, from `Examples/FrogletJava/targets`:

```bash
frog run main.flet
#   Hello Ada, from FletVm
#   8
frog build --java greet.flet --java-package com.acme.greet --class Greet --engine jvm -o build/jvm
javac --release 22 -cp ../../../build/runtime/froglet-runtime.jar:build/jvm/classes -d build/jvm/bin \
    $(find build/jvm/src -name '*.java') java/greet/Main.java
java -cp build/jvm/bin:../../../build/runtime/froglet-runtime.jar:build/jvm/classes greet.Main
#   Hello Ada, from the JVM, as class files
#   4
```
