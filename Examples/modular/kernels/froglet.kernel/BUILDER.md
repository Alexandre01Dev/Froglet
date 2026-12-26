# Build Froglet functions with labels, typed calls and error handlers

[builder.flet](builder.flet) is a standalone Froglet library. `Builder(1, resultType)`
starts a unit with one exported function, `built`, taking one `Int` argument
and returning an `Int` or `Bool`. You can add private helpers to that unit.
Pin version `1` at the call site. `kernel.API_VERSION` reports the version
installed; the constructor rejects other versions with `BuilderVersion`.

The optional third argument specifies zero to eight entry parameters:
`Builder(1, "Int", ["Bool", "Int"])` takes a flag and an integer;
`Builder(1, "Bool", [])` takes no arguments. Use `argument(i)` with a
zero-based index. `input()` is shorthand for `argument(0)`.
The VM adapter's `runGraphInputs(b, arguments, budget)` checks the count and
types before execution, throwing `BuilderArgument` on a mismatch.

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

## Nested calls

This unit computes `100 + adjust(n, negative(n))`. For negative inputs,
`adjust` calls `bonus()` and adds 10 to `n`. The entry returns 108 for
`-2` and 105 for `5`.

```flet
include "froglet.kernel/builder.flet" as kernel;

var b = kernel.Builder(1, "Int");
var adjust = b.helper(["Int", "Bool"], "Int");
var negative = b.helper(["Int"], "Bool");
var bonus = adjust.helper([], "Int");

b.integer(100); b.input(); b.input();
b.call(negative); b.call(adjust); b.add(); b.ret();

negative.input(); negative.integer(0); negative.less(); negative.ret();
var done = adjust.label();
adjust.argument(0); adjust.argument(1); adjust.jumpIfFalse(done);
adjust.call(bonus); adjust.add();
adjust.mark(done); adjust.ret();
bonus.integer(10); bonus.ret();
print(b.source());
```

`helper(parameterTypes, resultType)` returns another `Builder` in the same
unit. It copies the signature at declaration time, so you can fill in the
bodies in any order. Each function has its own labels, locals, regions and
operand stack. `argument(i)` pushes parameter `i`, starting at zero. `input()`
is shorthand for `argument(0)`. An invalid index raises `BuilderArgument`.

`call(callee)` takes a builder handle. Push arguments in declaration order.
The verifier matches the top of the stack against the callee's parameter
types, consumes those slots and pushes the declared result. In the example,
the stack changes from `[I I I]` to `[I I B]` to `[I I]` across the two
calls. The first `I` holds 100 throughout. Missing arguments raise
`BuilderStack`; wrong argument types, wrong order or an invalid return type
raise `BuilderType`.

`verify()` and `source()` on any member check the entire unit. Every helper
must be reachable from the entry. A foreign callee or an unused helper
raises `BuilderCall`. A topological check rejects direct and indirect recursion
with `BuilderRecursion`, including cycles on conditional paths. Body errors
in a multi-function unit identify the function by declaration order: 0 is
`built`, 1 is `helper1`, and so on. Only `built` is exported.

## Throw and catch an integer

This function returns nonnegative inputs unchanged. A negative input
raises a Builder error carrying the input. The handler adds 10 to that
value, so `built(-2)` returns 8.

```flet
include "froglet.kernel/builder.flet" as kernel;

var b = kernel.Builder(1, "Int");
var ok = b.label();
b.beginTry();
b.input(); b.integer(0); b.less(); b.jumpIfFalse(ok);
b.input(); b.throwError();
b.mark(ok); b.input();
b.beginCatch();
b.integer(10); b.add();
b.endTry();
b.ret();
print(b.source());
```

`beginTry()` requires an empty stack. A successful path skips the catch.
`throwError()` requires exactly one `Int` and ends that path. The nearest
enclosing try receives the error, including errors raised by a callee.
The handler starts with just the integer payload. Values pending on the
caller's operand stack are discarded; its locals retain their values.
Store the payload in an `Int` local if the handler needs an empty stack.
The verifier checks every catch with this initial state, even when the try
contains no throwing operation.

`endTry()` closes the catch. Paths that continue after it must agree on
the whole stack. Either arm may return or jump out. Labels inside an arm
can be reached by jumps within that arm, including from nested blocks.
Jumps from outside into either arm or from one arm into the other raise
`BuilderRegion`. A throw in a catch goes to the next enclosing try or to
the caller. To propagate the same integer, call `throwError()` with the
payload still on the stack. This creates a fresh error.

Use exactly one nonempty try and one nonempty catch per block. Missing,
extra, empty or improperly nested arms raise `BuilderHandler`. One try/catch
uses one of the 32 region slots and `beginTry()` counts as one instruction.
`beginProtected()` remains a branch boundary with no handler. A `Bool`
payload raises `BuilderType`; missing or extra operands and nonempty try
entry stacks raise `BuilderStack`. There is no `finally`, filter, arbitrary
error type, or facility to inject an error message.

The generated Froglet wraps protected calls and throws in `try`/`catch`.
An escaping error is a Froglet `Error` with code `BuilderThrown` and the
decimal payload as its message. Other error codes propagate unchanged.
Each invocation of `built` in a unit with error instructions owns a single
`List<Int>` slot shared with its private helpers. A handler copies the
payload from that slot on entry, preserving the full integer without
parsing the message. Units without error instructions retain their previous
source and function signatures.

## Read a verified unit

`graphs()` on any builder verifies the entire unit and returns a fresh
`List<Graph>` in declaration order, starting with the entry. Each graph
contains `parameters` (for example `"BI"`), `result` (`"B"` or `"I"`),
`locals` (one such letter per slot), `targets` and `steps`. All indices
are zero-based. The lists are detached: edits to one snapshot cannot
affect the builder or another snapshot. A consumer that modifies a copy
is responsible for verifying its changes.

```flet
var unit = b.graphs();
var entry = unit[0];
for (step in entry.steps) {
    if (step.op == "branch" || step.op == "jump") {
        print("target instruction", entry.targets[step.arg]);
    }
}
```

Each `Step` preserves the internal `op` and `arg`:

| `op` | `arg` |
| --- | --- |
| `input` | Parameter index |
| `integer`, `boolean` | Signed literal or 0/1 |
| `load`, `store` | Local index |
| `jump`, `branch`, `mark` | Label index in reservation order; `targets[arg]` is the index of its `mark` instruction. `branch` jumps on false. |
| `call` | Function index in the unit |
| `add`, `subtract`, `multiply`, `less`, `lessOrEqual`, `greater`, `greaterOrEqual`, `equal`, `not`, `return`, `throw` | 0 |
| `try` | Handler index in opening order |

`beginCatch()` and `endTry()` are delimiters without their own steps.
Use `functionsWithHandlers()` for a fresh verified snapshot with both
`graph` and `handlers` per function. `handlers[step.arg]` for a `try`
gives `[start, catchAt)` and `[catchAt, after)` in step indices.
`start` is the `try` instruction. Normal completion skips the catch.

## Define a local operation

`b.expression()` verifies a single-function unit and returns a closed anonymous
function. Units with helpers require `b.source()` or the bytecode adapter.
The [score example](../../kernel-builder/README.md) shows how a restricted
extension can request an operation with `bonus=builder1 Int input int:2 add return`.
The compiler constructs the Builder itself, verifies it, and applies the
function to the argument in the generated program. `extend` cannot pass in
function text, import Builder code or run that function in the compiler.

For a straight-line operation, `expression()` emits an ordinary function body
without a program counter or loop. For example:

```flet
var twice = kernel.Builder(1, "Int");
twice.input(); twice.input(); twice.add(); twice.ret();
print(twice.expression());
```

```flet
(fun(arg: Int): Int {
    return arg + arg;
})
```

This expression takes 46 bytes of Froglet source, down from 337 at `a0032651c`.
The caller supplies one argument, evaluated once even if the body reads it
several times or ignores it. A load saves the value before any later store.
Addition, subtraction and multiplication run in instruction order with Froglet's checked `Int` arithmetic.
Marks alone need no code. Jumps, conditional branches, throws and handlers
keep the full control-flow translation. Both paths verify the entire graph
on every call. `source()` still uses a program counter for every function.

## Emit bytecode directly

The optional [compiler adapter](../../../../Tools/FletSelfHost/Kernel/GraphBytecode.flet)
accepts a `Builder`, verifies the unit again and constructs a `BytecodeModule`.
It does not compile `source()` or take edited snapshots. Use `graphModule(b,
source, span)` to attribute the unit to one source location. The closed
module has a `Halt` initializer. Function 0 is `built`; further functions are
the unit's typed helpers. The adapter does not register a language extension.

The [VM adapter](../../../../Tools/FletSelfHost/Kernel/GraphMachine.flet)
provides `graphBytes(b)` and `runGraph(b, input, budget)`. The latter
serializes the module, reads it back and invokes function 0 on a fresh VM.
The instruction budget defaults to 100,000 and must be between 1 and
1,000,000. `BuilderBudget` reports exhaustion. No graph operation can call
a native function, import a module or access the VM's private payload slot.
The builder program itself runs in its caller's environment.

The VM wraps thrown integers as `FLET4000`. A private module slot preserves
the original integer across unwinding. Handlers rethrow other VM errors.
`runGraph` reports an escaping integer as `BuilderThrown` with its decimal
message and other execution errors as `BuilderExecution` with the VM code.
The raw module uses the VM's own error codes.

Run this example from the repository root with a self-hosted compiler.
It assembles the compiler and VM in a fresh directory, copies `builder.flet`
to `Kernel/Builder.flet`, and checks the loop, nested calls, jumps out of
`try`, exception handling, integer overflow and instruction limits:

```sh
bash Tools/FletSelfHost/tests/kernel_graph.sh /absolute/path/to/frog "$TMPDIR"
```

## Instruction and verification rules

| Method | Effect |
| --- | --- |
| `input()`, `argument(i)` | Push the first argument or the argument at position `i`. |
| `integer(n)`, `boolean(value)` | Push a signed 32-bit integer literal or a Boolean literal. Arithmetic uses Froglet `Int`. |
| `call(callee)` | Replace the argument slots with the callee's single result. |
| `local(typeName)` | Allocate a function-local slot. `"Int"` starts at 0 and `"Bool"` at false. |
| `load(slot)`, `store(slot)` | Push the slot's value or pop one value of its declared type into it. |
| `add()`, `subtract()`, `multiply()` | Pop two integers. Push `first + second`, `first - second` or `first * second`, in push order. |
| `less()`, `lessOrEqual()`, `greater()`, `greaterOrEqual()` | Compare two integers in push order and push the Boolean result. |
| `equal()` | Pop two integers or two Booleans and push whether they are equal. Mixed types raise `BuilderType`. |
| `logicalNot()` | Invert one Boolean. Its graph step is `not`. |
| `label()`, `mark(label)` | Reserve a target, then bind it exactly once. Each mark counts as an instruction. |
| `jump(label)`, `jumpIfFalse(label)` | Transfer control directly, or pop a `Bool` and transfer only when false. |
| `beginProtected()`, `endProtected()` | Open and close a lexical region. Normal sequential entry is allowed. A jump may stay in its region or exit to an ancestor. |
| `beginTry()`, `beginCatch()`, `endTry()` | Delimit a protected body and its handler. On error the handler receives one `Int`. |
| `throwError()` | Throw the only stack value, an `Int`, to the nearest enclosing handler or the caller. |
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
instructions and graphs without a reachable return or escaping throw.

`BuilderLimit` caps each function at 256 instructions, 64 labels, 32 locals,
32 stack slots, 32 protected regions and 8 parameters. It also checks the
literal range. A unit can contain 16 functions including the entry. Verification
allows at most 1024 instructions and 64 call sites across the unit. Repeated
calls to the same helper count separately. With recursion excluded, at most
16 functions in the unit can be active at once. Loops can still run forever
or execute a call site many times.

`source()` always verifies the current graph before returning a module.
Each generated function uses a program counter and typed variables for
stack slots. Identifiers come from fixed templates and internal indices.
Type names select between two fixed spellings. The API accepts no source
fragments, caller-supplied identifiers or textual literals. Keep each unit
in its own module and use include aliases for multiple units. On Web, print
large modules in chunks to avoid truncating a single `print` call; see
the end of [verify_builder.flet](tests/verify_builder.flet).

This version emits Froglet source only. The caller handles compilation and
execution. External calls, direct bytecode emission, compiler hooks and
execution budgets are outside this example.

## Run the Web test

From `Examples/modular/kernels`, use Node.js and a Froglet-built `frog`.
Set `RUNTIME` to the full checkout when running from a sparse worktree.

```sh
FROG=/path/to/frog RUNTIME=/path/to/full/checkout node froglet.kernel/tests/builder_web.mjs
```

The [driver](tests/builder_web.mjs) creates a temporary project and uses it
as `HOME`. It checks and builds [the generator](tests/verify_builder.flet)
for Web, then runs it with the repository's Node.js page runner. The generator
checks invalid graphs and produces nine modules and six anonymous functions.
The driver checks the size and shape of the generated expressions, then tests
argument evaluation, local reads, overflow, branches and a handler. It compares the
five original modules with their SHA-256 digests from `41e6ff2ed`, then
checks, builds and runs a second Web program importing all nine. It asserts
`32 * n - 1` for the single-function boundary case and `n` for a unit with
16 functions, 8 parameters on one helper, 64 call sites and 1024 instructions.
It also tests direct throws, jumps out of a try, escaping errors, propagation
through two calls, throwing from a catch and 32 nested handlers. The columns
are `n`, sum, `n >= -1`, the nested call result and the recovery result.
Recovery adds 15 to negative inputs across two handlers; the normal path
adds 100 and skips both.

```text
builder checks passed
-2 0 false 108 13
-1 0 true 109 14
0 0 true 100 100
1 1 true 101 101
5 15 true 105 105
10 55 true 110 110
```
