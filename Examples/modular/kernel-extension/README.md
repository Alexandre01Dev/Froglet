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

### Optional host review

For a trusted local project, the host can also restrict the bytecode machine
to specific kernel inputs. With the variable unset, the usual project grants
and VM restrictions apply. To review a kernel, run:

```sh
FROG_KERNEL_PINS=review frog lower totals.calc
```

This command intentionally fails before compiling or running `extend`. Review
the files locally, then supply the 64 lowercase hex digits after `sha256:` as
`FROG_KERNEL_PINS` in the environment that starts `frog` or its language server.
Keep the list outside the project. Up to 64 digests may be separated by commas.
An empty or malformed list refuses execution. The list never grants permission
on its own. Builds with this variable set skip artifact lookup and storage.

The digest covers the VM profile, language, version, entry, granting manifest,
owner grammar, included and extended grammar files, kernel source, any policy
grammar and the lowered kernel. It includes paths and effective text, including
editor changes. Moving the project or editing a comment can require review.
The [test](../../../Tools/FrogCliSelfHost/tests/KernelPins.sh) computes a digest
independently using length-prefixed UTF-8 fields with UTF-16 lengths.

This check applies only to the API 1 kernel in the restricted VM. It does not
authorize native extensions, approve the generated program or its dependencies,
or restrict filesystem reads. Use trusted folders: paths can follow links.

The only declaration is `export fun extend(language: String, version: String): String`.
The arguments are the grammar's id and version. The result `combine=product`
adds `calc.combine` with the signature and body of `calc.product`.

For [several aliases](../kernel-many/README.md), separate the pairs with
`\n` (LF). Return 1 to 16 lines of `alias=operation`, without spaces, blank
lines or a final newline. Both names must be unqualified identifiers.
Each alias must be new and appear only once. A target may name another
alias in the same answer, in either order. Every chain must end at a local
operation declared in the grammar or a [verified Builder definition](../kernel-builder/README.md)
in the same answer. A kernel cannot
extend `core` or refer to another language's operations.

The compiler checks the whole answer before adding any aliases. A duplicate,
missing target, cycle or malformed line rejects the entire answer (FLET1751).
The ordinary grammar checks still reject cycles through operation bodies
and wrong arguments. The VM cannot supply Froglet source or bytecode.

## Writing the extension in a project language

Change the `languages` block in `project.pad` to
`languages { calc = "calc.fgram", policy = "policy.fgram" }` and the kernel
in `calc.fgram` to `kernel = "extend.policy"`. Keep the same grant.
[The policy](extend.policy) says `combine = product`. Change `product` to
`sum` and `frog run totals.calc` prints `13` instead of `42`.

The host resolves the module's syntax using the granting project's file,
folder and extension selectors. It reads a standalone project grammar
(at most 65,536 characters) with no kernel, runtime, `extends`, `include`
or `from` module. This prevents recursive loading. The module and its
generated Froglet are each limited to 4,096 characters. The resulting
function goes through all the same syntax, instruction and permission
checks as `extend.flet`. Data readers and registry entries cannot supply
this grammar.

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

## In the editor

Open this project in `frog lsp`. The project must be inside a workspace
folder and its saved manifest must map the grammar in `languages` and
grant `lowering-code`. An open manifest can revoke that permission before
it is saved. It cannot override a revocation on disk. Opening an
unmapped grammar called `calc` does not give it this project's permission.
The editor uses the same restricted VM as `frog lower`. `frog doc` and
registry inspection never run the kernel.

Hover over `calc.combine` in the lowering or `combine` in `totals.calc`.
Go to Definition selects `product` in `calc.fgram`. Edit `extend.flet` to
return `combine=sum` and the same request selects `sum`. A source keyword
links to an alias only when the matching rule's lowering calls that alias.
The grammar editor sees its own edits immediately. Source files use the
saved grammar, as for other languages.

Removing the grant or breaking the kernel clears the alias and reports the
problem on the grammar and its source. Closing an unsaved kernel restores
the version on disk. A kernel grammar and its generated module never serve
as the last valid answer after a failed check.

A grammar cannot inherit a kernel through `extends`. There is no native
extension or operation replacement. The host checks Builder steps after
the restricted VM returns. The project permission
applies only to restricted bytecode.
