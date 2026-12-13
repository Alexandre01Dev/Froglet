# FrogJava: Froglet libraries from Java

The Java side of `frog build --java` (contract: `Docs/froglet/java.md`).

```
runtime/            dev.froglet.* — FrogletModule, FrogletException; embed/ (FFM, native loader, hot reload); jvm/
runtime/pom.xml     coordinates dev.froglet:froglet-runtime, for publishing
sample/             scoring.flet (and scoring-v2.flet for the reload check), java/demo/Main.java, expected.txt
scripts/            build-native.sh, build-runtime.sh, test.sh
```

## Use it

```bash
frog build --java scoring.flet --java-package com.acme.scoring -o build/java
#   build/java/src/com/acme/scoring/Scoring.java, Counter.java …
#   build/java/resources/com/acme/scoring/Scoring.fletbc
```

Add `build/java/src` as Java sources and `build/java/resources` as resources of your project, and
`froglet-runtime.jar` as a dependency, then:

```java
long points = Scoring.score(7, 2);
Counter ada = new Counter("Ada");
ada.add(10);
```

Run with `--enable-native-access=ALL-UNNAMED` (Java 24+ warns without it; an executable jar can say
`Enable-Native-Access: ALL-UNNAMED` in its manifest, as the runtime jar does).

### Hot reload

Run the program with `-Dfroglet.reload=build/java/resources/com/acme/scoring`, edit `scoring.flet`, and run
`frog build --java` again: the program reloads `Scoring.fletbc` when it changes, keeps the module's globals that kept
their name and kind, and refuses the objects made by the old code (`FLETJ2001`). Rebuild with `frog build --java`, not
`frog build --bytecode`: the classes' members are called through glue functions only `--java` compiles in.
`Scoring.module().reload(path)` and `.watch(path)` do the same from code.

## Build and test

```bash
bash scripts/build-native.sh  /tmp/native          # FletVm's embedding library for this machine (clang, ~1 min)
bash scripts/build-runtime.sh /tmp/rt /tmp/native  # froglet-runtime.jar with that library inside
bash scripts/test.sh /tmp/frogjava-test            # all of it, then the sample against sample/expected.txt
```

`FROGLET_EMBED_NATIVE=<folder>` makes `test.sh` reuse a native build. A jar for several platforms: build the native
folder on each and pass them with `FROGLET_NATIVE_EXTRA` (see `build-runtime.sh`).
