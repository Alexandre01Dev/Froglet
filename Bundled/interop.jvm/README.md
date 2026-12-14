# interop.jvm

`interop.jvm` gives a Froglet program that runs on the JVM what the Java side hands it: the command line's
arguments, system properties (`-Dname=value`), environment variables and the JVM's own facts. It exists on the jvm
target only (FROGLET_SPEC.md §15.4.16): use it from a `target jvm` file, an `@target(jvm)` variant or a
`when target` jvm arm. Docs/froglet/java.md, "Java's parameters".

## Use it

```flet
target jvm
include interop.jvm as jvm;

export fun mode(): String { return jvm.property("app.mode", "dev"); }
```

`args()`, `property(name, fallback)`, `env(name, fallback)`, `version()`, `vendor()`, `maxMemory()`.
Example: `Examples/FrogletJava/params` (`frog run --target jvm main.flet -- one two`).
