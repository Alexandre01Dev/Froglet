# Froglet from Java: runnable examples

Three examples, each with the commands that run it. They need `frog` on the `PATH`, a JDK 22 or newer (`javac`,
`java`) and, for the embedded engine only, clang (it builds FletVm's native library once, about a minute).
Every command below is run from the repository's root in Git Bash (Windows) or a shell (Linux, macOS).
On Windows the class path separator is `;` instead of `:`.

The contract behind them is `Docs/froglet/java.md`; the target axis is `FROGLET_SPEC.md` §15.4.16.

## Runnable jars, in one command

`build-jars.sh` builds frog, FletVm's native library and the runtime, then four jars that each hold everything
(`java -jar` is enough, no class path, no flag). From PowerShell on Windows, in the repository's root:

```powershell
& "C:\Program Files\Git\bin\bash.exe" Examples/FrogletJava/build-jars.sh C:/lf-build/frogjava-demo
java -jar C:\lf-build\frogjava-demo\scalar-jvm.jar        # FletJvm class files: Java 17+
java -jar C:\lf-build\frogjava-demo\scalar-embedded.jar   # FletVm through FFM: Java 22+
java -jar C:\lf-build\frogjava-demo\greet-jvm.jar         # Hello Ada, from the JVM, as class files / 4
java -jar C:\lf-build\frogjava-demo\greet-embedded.jar    # Hello Ada, from FletVm / 8
```

Both `scalar` jars print the same nine lines (`score 460` … `sums 166167000`).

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

It prints `frogjava: engine embedded prints the 9 expected lines` and the same for `jvm`. The jvm build by hand:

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

## 3. Code per target: `@target`, `when target`, `abstract fun` (`targets/`)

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
