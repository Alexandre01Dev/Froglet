# Choose a documented implementation

[targets.flet](targets.flet) answers a question for a tool: which declaration
would cover this target and platform? It uses one [inspection snapshot](README.md).
The query performs no I/O, loads no implementation and leaves the compiler's
choice of operations unchanged. A match says nothing about whether a body
compiles or runs correctly.

## Example

For [one file with several implementations](../../kernel-targets/README.md),
use `var page = kernel.readVariants(text, 1);` then
`targets.select(1, page, "notice.message", [], "web", "web")`.
The snapshot retains all three functions. Its operation has a null
`implementation` until selection, and the returned choice carries the selected
export. `kernel.read` keeps its original rule that duplicate names are errors.
`readVariants` preserves duplicates for inspection; `select` checks the
signatures and availability of every alternative, even a nonmatching one.
Two equally specific matches for the same name are ambiguous.

`frog-grammar-doc/1` gives each operation one `from` reference. To compare
several files, declare an operation in each namespace and tell the query
which names belong together. For example, a grammar can include:

```fgram
operations kernel {
    add(left: Expression, right: Expression): Expression = from "kernel.flet"
}
operations vm {
    add(left: Expression, right: Expression): Expression = from "vm.flet"
}
operations server {
    add(left: Expression, right: Expression): Expression = from "server.flet"
}
```

Each file exports `add(left: Int, right: Int): Int`. Give `kernel.flet` the
header `target native, web, jvm`, `vm.flet` the header `target jvm`, and
`server.flet` the header `target native, jvm` with both `@platform(linux)`
and `@target(jvm)` on `add`. Pass the text of `frog doc variants.fgram --json`
to this function:

```flet
include "froglet.kernel/inspect.flet" as kernel;
include "froglet.kernel/targets.flet" as targets;

fun report(text: String) {
    var page = kernel.read(text, 1);
    List<String> alternatives = ["vm.add", "server.add"];
    var linux = targets.select(1, page, "kernel.add", alternatives, "jvm", "linux");
    print(linux.operation.qualifiedName, linux.file, linux.slot, linux.signature);
    print(targets.select(1, page, "kernel.add", alternatives, "jvm", "macos").file);
    print(targets.select(1, page, "kernel.add", alternatives, "native", "ios").file);
}
```

The three selections are `server.flet`, `vm.flet` and `kernel.flet`. Only
the last has `portable == true`. The selected `operation` retains the source
reference, grammar signature, documentation and export from `inspect.flet`.

## Selection API version 1

`targets.select(1, page, name, alternatives, target, platform)` considers
`name` and exactly the listed alternatives. Pass `[]` for a single operation.
The first argument pins `targets.API_VERSION` independently of the grammar
version and the document format.

| Target | Concrete platforms | Document slots |
|---|---|---|
| `native` | `windows`, `macos`, `linux`, `android`, `ios` | the platform name |
| `web` | `web` | `web` |
| `jvm` | `windows`, `macos`, `linux` | `jvm:windows`, `jvm:macos`, `jvm:linux` |

1. All candidates must have the same grammar shape after removing the
   namespace and the same printed export signature, including parameter
   names. Parameters need explicit types, and an `Expression` needs a
   declared result type. The export name, parameters and result must agree
   with the printed signature. This compares declarations without resolving types.
2. `declaredAvailability` on the function already incorporates file selectors.
   If the file lists slots, the function must stay within them. A function
   annotation can supply evidence when the file has no selector. Every named
   candidate must have usable evidence, even when a fallback exists.
3. Keep the candidates covering the requested slot. A unique match wins.
   Among several, one must cover a strict subset of every other matching
   declaration's slots. Order never breaks ties. For example, `target jvm`
   and `@platform(linux)` overlap on `jvm:linux`; a declaration limited to
   that single slot resolves the ambiguity.
4. A portable fallback must explicitly cover all nine slots. The compiler's
   target list alone cannot establish portability. In particular, the original
   classroom `kernel.add` has unknown availability and mini-Go's `kernel.add`
   is inline. Neither supplies selectable export evidence.

Errors name the requested operation. `TargetVersion` and `TargetUnknown`
reject unsupported versions and pairs. `TargetUnavailable` means a missing
operation, compiler target or matching implementation. `TargetEvidence`
covers missing exports and unknown, empty, repeated or inconsistent slots.
`TargetSignature` reports incomplete or incompatible signatures.
`TargetAmbiguous` reports duplicate candidates or unresolved overlaps.

## Run the web test

From `Examples/modular/kernels`, with Node.js and a Froglet-built `frog`:

```sh
FROG=/path/to/frog node froglet.kernel/tests/targets.mjs
```

For a sparse checkout, set `RUNTIME` to the full checkout. The driver uses a
temporary `HOME` and collects real JSON from classroom, mini-Go and a temporary
grammar with twelve implementation files. It also damages a copy to test
invalid metadata. Only the Froglet query and its tests are built for web and
run under Node. The inspected files contain top-level throws.

```text
native/linux -> machine.flet
web/web -> browser.flet
jvm/linux -> server.flet
jvm/macos -> vm.flet
native/ios -> kernel.flet (portable)
target checks passed
```
