# Build a function with labels

[builder.flet](builder.flet) is a standalone Froglet library. Each `Builder`
constructs one function with one `Int` argument and an `Int` or `Bool` result.
Pin version `1` at the call site. `kernel.API_VERSION` reports the version
installed; the constructor rejects other versions with `BuilderVersion`.

## A backward `goto`

From `Examples/modular/kernels`, this program prints the source of a function
that sums the integers from 1 through its argument. It returns 0 for an empty
range. The loop carries the running sum on the stack and keeps the index in a
local.

```flet
include "froglet.kernel/builder.flet" as kernel;

var b = kernel.Builder(1, "Int");
var index = b.local("Int");
var more = b.local("Bool");
var again = b.label();
var done = b.label();
b.integer(0);
b.beginProtected();
b.mark(again);
b.load(index); b.input(); b.less();
b.store(more); b.load(more); b.jumpIfFalse(done);
b.load(index); b.integer(1); b.add(); b.store(index);
b.load(index); b.add();
b.jump(again);
b.endProtected();
b.mark(done);
b.ret();
b.verify();
print(b.source());
```

At `again`, the first visit and the backward jump both bring one `Int`.
`jumpIfFalse` consumes the comparison, so the exit also carries one `Int`.
Save the returned source as `sum.flet` in the consuming project:

```flet
include "sum.flet" as sum;
print(sum.built(10)); // 55
```

## Instruction and verification rules

| Method | Effect |
| --- | --- |
| `input()`, `integer(n)`, `boolean(value)` | Push the argument, a signed 32-bit integer literal, or a Boolean literal. Arithmetic and the argument use Froglet `Int`. |
| `local(typeName)` | Allocate a function-local slot. `"Int"` starts at 0 and `"Bool"` at false. |
| `load(slot)`, `store(slot)` | Push the slot's value or pop one value of its declared type into it. |
| `add()`, `less()` | Pop two integers. Push their sum or the result of `first < second` in push order. |
| `label()`, `mark(label)` | Reserve a target, then bind it exactly once. Each mark counts as an instruction. |
| `jump(label)`, `jumpIfFalse(label)` | Transfer control directly, or pop a `Bool` and transfer only when false. |
| `beginProtected()`, `endProtected()` | Open and close a lexical region. Normal sequential entry is allowed. A jump may stay in its region or exit to an ancestor. |
| `ret()` | Require exactly one value of the declared result type and return it. |

Handles belong to their issuing builder. Foreign or fabricated handles fail
immediately (`BuilderLabel`, `BuilderLocal`). Unbound and duplicate labels
also raise `BuilderLabel`. Regions have distinct identities even at equal
depth. Unbalanced regions and jumps into a child or sibling raise
`BuilderRegion`.

`verify()` starts at instruction 0 with an empty stack. A worklist visits both
successors of every conditional, even for constant conditions. The first
arrival fixes the full stack at that instruction; later arrivals must match
its height and every type (`BuilderJoin`). Diagnostics use zero-based
instruction numbers, `I` for `Int` and `B` for `Bool`, bottom first.
Underflow and extra return values raise `BuilderStack`; wrong types raise
`BuilderType`. `BuilderFlow` covers falling off the end, unreachable
instructions and graphs without a reachable return.

`BuilderLimit` caps each function at 256 instructions, 64 labels, 32 locals,
32 stack slots and 32 protected regions in total. It also checks the literal
range. These bounds cover construction and verification. A valid function
can still loop forever for some inputs.

`source()` always verifies the current graph before returning a module.
The generated `built` function uses a program counter and typed variables for
stack slots. Identifiers come from fixed templates and internal indices.
Type names select between two fixed spellings. The API accepts no source
fragments, caller-supplied identifiers or textual literals. Keep each
`built` in its own module and use include aliases for multiple functions.

This version emits Froglet source only. The caller handles compilation and
execution. Regions enforce branch boundaries only; exception handling, calls,
direct bytecode emission, compiler hooks and execution budgets are outside
this example.

## Run the Web test

From `Examples/modular/kernels`, use Node.js and a Froglet-built `frog`.
Set `RUNTIME` to the full checkout when running from a sparse worktree.

```sh
FROG=/path/to/frog RUNTIME=/path/to/full/checkout node froglet.kernel/tests/builder_web.mjs
```

The [driver](tests/builder_web.mjs) creates a temporary project and uses it
as `HOME`. It checks and builds [the generator](tests/verify_builder.flet)
for Web, then runs it with the repository's Node.js page runner. The generator
checks invalid graphs and produces three modules. The driver checks, builds
and runs a second Web program importing those modules unchanged. It asserts
`32 * n - 1` for the graph at all five size limits and checks the printed
columns `n`, sum and `n >= -1`:

```text
builder checks passed
-2 0 false
-1 0 true
0 0 true
1 1 true
5 15 true
10 55 true
```
