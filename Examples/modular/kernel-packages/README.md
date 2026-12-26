# Install two languages with one syntax and separate kernels

Run these commands from `Examples/modular/kernel-packages` in a checkout:

```bash
registry="$HOME/.frog/sum-languages/1.0.0"
bash install.sh "$registry"
export FROGLET_LANGUAGES="$registry"
frog lower --no-cache app/math.wrapsum
frog lower --no-cache app/math.capsum
frog run --no-cache app/main.flet
```

The last command prints:

```text
-2147483648
100
2147483648
```

Both input files contain `increment(x) = x + 1;`. The first result wraps as a
signed 32-bit integer, the second stops at 100, and the last uses Froglet's own
addition. [The application](app/main.flet) includes the two input files directly.
Its [project.pad](app/project.pad) only includes `std`. Other projects in the
same environment use the installation without copying any grammar or runtime.

## What to distribute

[install.sh](install.sh) assembles a registry from this example and the
[local kernels](../kernels/froglet.kernel). Distribute the resulting registry
directory. `FROGLET_LANGUAGES` takes its **absolute path**, one level above
the two `language.json` files. For a project-only installation, use
`bash install.sh /absolute/path/to/project/.froglet/languages` instead.

```text
1.0.0/
  wrapsum/                 capsum/
    language.json            language.json
    main.fgram               main.fgram
    syntax.fgram             syntax.fgram
    sum.fgram                sum.fgram
    kernel/add.flet          kernel/add.flet
```

The [wrapsum](wrapsum/language.json) and [capsum](capsum/language.json)
manifests associate each extension with its package's `main.fgram`. The
installer takes one snapshot of [syntax.fgram](syntax.fgram) and
[sum.fgram](../kernels/froglet.kernel/sum.fgram) per release. Each piece
has two read-only hard links, so the destination filesystem must support
hard links. Each installed directory also works independently if copied
to another registry. Keep releases immutable: editing a shared file in
place would affect both languages in that release.

Each grammar binds `kernel.add` with `from "kernel/add.flet"`. These files
are independent: [int32.flet](../kernels/froglet.kernel/int32.flet) for
`wrapsum` and [capped.flet](../kernels/froglet.kernel/capped.flet) for
`capsum`. Even the generated `include "../kernel/add.flet"` is identical.
It resolves from the language's virtual `.lowered` directory inside each
package. Neither the application directory nor a sibling package supplies
that module.

## Select and verify a release

Install updates into fresh directories. The installer refuses to overwrite
either language. With two releases available, put the preferred one first:

```bash
export FROGLET_LANGUAGES="$HOME/.frog/sum-languages/2.0.0:$HOME/.frog/sum-languages/1.0.0"
```

Use `;` between directories on Windows. The registry takes the first entry
for each language **id**. A project-local `.froglet/languages` takes priority
over the environment. If the first registry supplies only `capsum`, `wrapsum`
can still come from the second. The `version` in the grammar is descriptive;
there is no version solver or per-file fallback to another release.

From the repository root, with a built `frog` and Node.js available:

```bash
FROG=/absolute/path/to/frog bash Tools/FletSelfHost/tests/kernel_packages.sh
```

The script builds the consumer for the web and runs it under Node. It stages
a test-only `capsum` 2.0.0 with a limit of 75, tests both search orders and
two projects, then checks refusal of a missing module and `../` paths into
another package through grammar `include`, `from` and Froglet `include`.
These tests cover path traversal; they do not establish symlink isolation.
The optional first argument is the parent for a fresh scratch directory.
