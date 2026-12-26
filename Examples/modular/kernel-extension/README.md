# Choose a local operation while compiling

Run these commands in this folder with the self-hosted `frog`:

```sh
frog lower totals.calc
frog run totals.calc
```

`combine 6 7` lowers to `print((6 * 7));` and prints `42`. Change the language
version in `calc.fgram` to `1.0.0` and it prints `13`. The same grammar and source
use a different operation because the compiler runs [extend.flet](extend.flet)
on the lowering bytecode machine.

## Contract

`kernel = "extend.flet"` names a file beside a project grammar. Its stem must
be a plain identifier. Declare the feature in [froglet-package.json](froglet-package.json)
and grant `features { calc.kernel = [lowering-code] }` in [project.pad](project.pad).
The feature name is the language id followed by `.kernel`. A package descriptor
alone grants nothing. Removing the grant gives FLET1750 before the host looks
up the extension file.

The only declaration is `export fun extend(language: String, version: String): String`.
The arguments are the grammar's id and version. The result `combine=product`
adds `calc.combine` with the signature and body of `calc.product`. Both names
must be unqualified. The target must already exist in the language's operation
library. The alias must be new. The ordinary grammar checks still reject
cycles and wrong arguments. The VM cannot supply Froglet source or bytecode.

## Limits

The host reads the file after authorization and checks its length before
lexing (4,096 characters, 256 tokens). The isolated compiler entry has no
project configuration. Imports, initializers, externs and other functions are
refused. The VM accepts only constant and local access, equality, boolean
operations, branches, pop, return and halt. Even unreachable instructions
are checked. There are no calls, file or network operations, timers, string
concatenation, collections or additional frames.

Each invocation has 4,096 instructions including startup (FLET5001).
The memory limits (FLET5002) are 1,024 characters across the arguments and
string constants, 64 constants, 16 local slots and 256 bytecode instructions.
The operand stack can grow by at most one slot per instruction. These bounds
cover VM values. The host still reads the whole source file, follows the
filesystem's links and uses its own memory for compilation.

This first step covers local project lowering and compilation. Grammar
inspection, documentation and registry lookups receive no grant. A grammar
cannot inherit a kernel through `extends`. There is no native extension,
operation replacement, Builder access or editor index of generated aliases.
The project permission applies only to restricted bytecode; it provides no
machine-local approval for native code.
