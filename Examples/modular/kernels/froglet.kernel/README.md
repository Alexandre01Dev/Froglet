# Inspect a language kernel

Copy [inspect.flet](inspect.flet) into a project with `std`. It reads the text
of a `frog-grammar-doc/1` document on native, web and JVM. It has no file or
process access. It never imports a referenced module, evaluates a lowering or
changes the caller's kernel.

Generate the input separately, for example from `Examples/modular/kernels`:

```sh
frog doc minic.fgram --json > minic.json
frog doc minigo.fgram --json > minigo.json
```

An application that already has these two strings can compare loads:

```flet
include "froglet.kernel/inspect.flet" as kernel;

fun compareLoads(cText: String, goText: String) {
    var c = kernel.read(cText, 1);
    var go = kernel.read(goText, 1);
    var ops = kernel.index([c, go]);
    for (name in ["minic.kernel.load", "minigo.kernel.load"]) {
        var op = ops[name];
        print(op.qualifiedName, op.declaration.shape);
        print(op.implementation?.signature);
    }
}
```

Mini-C exports `load(pointer: Pointer<Int>): Int`. Mini-Go exports
`load<T>(view: Slice<T>, index: Int): T`. Within one language use the exact
grammar name, e.g. `c.operations.get("kernel.load")`. A missing key returns
`null`. The index prefixes every name, including cited `core` operations,
with the language id so each document keeps its own context.

## What the document says

- `kernel.read(text, 1)` pins API version 1 (`kernel.API_VERSION`). The
  returned `language`, `version` and `doc` describe the grammar. `types`
  lists grammar signatures returning `Type`. Exported types stay with their
  files, e.g. `c.libraries["froglet.kernel/pointer.flet"].types` contains
  `record Pointer<T>`.
- `op.declaration` gives the grammar's `name`, `library`, `shape`, `doc`,
  `origins`, ordered `parameters` (`name`, `kind`, `optional`, `many`),
  `result`, `lowering`, `calls` and `from`. Optional fields can be `null`.
- `op.implementation` matches `from.file` **and** `from.name`. It gives the
  exported `signature`, ordered parameters with nullable `type`, nullable
  `result` and `declaredAvailability`. An inline operation has no `from`.
  A reference without a documented export keeps its `from` and has a null
  implementation. Check the library's `inspected` flag for foreign modules.
- `compilerTargets` lists the compiler's back ends. The file and function
  each have their own `declaredAvailability`. Function slots already account
  for file restrictions. A slot such as `jvm:linux` records a declaration;
  `null` means unknown. The reader makes no prediction about successful builds.

`KernelVersion` names an unsupported API version. `KernelFormat` rejects
missing and unknown document formats before decoding the body. `KernelDocument`
reports malformed input, missing required data or broken library references.
`KernelCollision` rejects duplicate operation names, file paths, functions in
one file and qualified keys in `kernel.index`. Extra JSON fields are ignored.
The reader only knows the declarations present in the supplied snapshot.

## Compare the four examples

[compare.flet](compare.flet) prints the function or inline lowering behind
an operation. Run the integration test from `Examples/modular/kernels` with
Node.js and a Froglet-built `frog`:

```sh
FROG=/path/to/frog node froglet.kernel/tests/web.mjs
```

Append `--native` to build the same consumer as a native executable and
compare its output with the web program. The JVM backend currently lacks
`std.json.tryParse` (`FLETJVM1001`), which this reader needs.

Set `RUNTIME` to a full Froglet checkout when using a sparse checkout. The
driver prints its temporary directory, uses it as `HOME`, collects fresh
`frog doc --json` output, checks and builds the consumer for web, and runs it
with the repository's Node.js page runner. It checks this output:

```text
minic.kernel.add -> froglet.kernel/int32.flet: add(left: Int, right: Int): Int
minigo.kernel.add -> core.add(left, right)
classroom.kernel.add -> froglet.kernel/capped.flet: add(left: Int, right: Int): Int
algebra.kernel.add -> froglet.kernel/symbolic.flet: add(left: Term, right: Term): Term
checks passed
```

The [Froglet checks](tests/verify.flet) also cover a temporary grammar with a
second `add`, explicit target selectors and a foreign module, plus invalid
documents derived from the generated data.

## JVM

Use the same `include`, `kernel.read(text, 1)` and `kernel.index` calls.
Native and web keep the `std.json` decoder. The JVM runtime lacks those
bindings, so `@target(jvm)` selects a local UTF-8 reader adapted from
`Tools/FrogletEvals/grader/Json.flet`. It accepts at most 64 nested JSON
containers and checks syntax even in unused fields. The JVM projection builds
the same records before the shared reference and collision checks.

Run the [JVM test](tests/jvm.mjs) from `Examples/modular/kernels` with Node.js
and Java 8 or later. Set `JAVA` to the Java executable if it is outside `PATH`.
As for the web test, set `RUNTIME` to a full checkout when using a sparse one.

```sh
FROG=/path/to/frog JAVA=/path/to/java node froglet.kernel/tests/jvm.mjs
```

The driver collects the four grammar documents again and builds the consumer
with `frog build --target jvm --java-release 8`. The jar runs the shared
kernel checks and [reader checks](tests/verify_json.flet) for Unicode escapes,
incorrect field types, malformed JSON, broken references and excessive nesting.
It prints the four comparison lines followed by `JVM checks passed`.
