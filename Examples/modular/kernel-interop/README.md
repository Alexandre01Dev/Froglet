# One operation backed by three languages

`sample.label` contains `label 42`. The grammar maps it to `label.format`
from [services.flet](services.flet). The four exports have one signature.
The compiler selects a variant before compiling the program. Each service
has a target header so its imports stay with that target.

| Target | Implementation | Output |
|---|---|---|
| Native | [Rust](labels.rs) via `interop.rust` | `Rust: 2a` |
| Web | [TypeScript](browser.ts) compiled by Froglet | `TypeScript: 42` |
| JVM | [Java](javaService.flet), `Long.toHexString(long)` | `Java: 2a` |

With Rust installed, run `frog run sample.label`. For the other targets,
use `frog build --target web sample.label -o web` or
`frog build --target jvm --java-release 8 sample.label -o labels.jar`
and `java -jar labels.jar`.

Remove the `@target(web)` variant and its import to use the portable Froglet
body on the Web (`portable: 42`). A broken selected implementation is a
compilation error. The fallback covers missing variants only.

These are program functions. None runs in the grammar reader or as an
`extend` hook. `frog doc label.fgram --json` reads the four signatures
without loading the foreign modules.
