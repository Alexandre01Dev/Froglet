# FletVm JIT examples

One small program per feature of the copy-and-patch JIT (`Host/native/fletvm_jit.c`, `Host/JitTier.flet`). Each one
prints a single number: the same with the JIT on and off. Times below are medians on the Windows PC (noisy, ×2);
the agents VM gives the real numbers (`~/fvx/jitcmp.sh`).

| Example | Feature | JIT off | JIT on |
|---|---|---|---|
| `nullable.flet` | `Int?`, `Float?`, `Bool?`: returned, `??`, `== null`, `!= null`, nullable locals | ~300 ms | ~3 ms |
| `refs.flet` | `ref` parameters of `Int`, `Float`, `Bool` (Void and non-Void functions) | ~420 ms | ~0.7 ms |
| `result.flet` | `Result<A, B>` of `Bool`, `Int`, `Float`, `String`: `Ok`, `Err`, `?`, `match` | ~470 ms | ~1.2 ms |
| `closures.flet` | lambdas, captured locals changed by a lambda, a fresh capture per iteration, higher-order calls | ~220 ms | ~4 ms |
| `objects.flet` | objects that never leave the function: constructor and methods inlined, fields in registers | ~720 ms | ~1.3 ms (8 ms with `FLETVM_JIT_SCALARS=off`) |
| `structs.flet` | structs copied on assignment and by-value calls, mutating methods: copies register to register | ~840 ms | ~1.5 ms (18 ms with `FLETVM_JIT_SCALARS=off`) |
| `dispatch.flet` | `List<Shape>` of three classes, methods called through the interface | ~500 ms | ~2.6 ms |
| `objectlists.flet` | Indexed writes, forward and reverse slices, shared objects after clear (43000) | 4.3 ms* | 0.11 ms* |
| `interfaceargs.flet` | Interface and concrete arguments, nested calls and shared mutation (42064) | 1.9 ms* | 0.031 ms* |
| `exceptions.flet` | `throw Error(code, message)`, `try`/`catch`, `error.code`, a try in the function that throws | ~480 ms | ~7 ms |
| `propagate.flet` | An Error crosses a Float, Bool and Void caller before a catch (111000) | 3.9 ms* | 0.085 ms* |
| `slices.flet` | slices read at indices (negative too) and measured, not copied | ~635 ms | ~27 ms (43 ms with `FLETVM_JIT_VIEWS=off`) |

\* Measured on the agents VM (main fcc831e6, 2026-12-19), median of runs 3 to 11 of `FLETVM_TIER=off FLETVM_REPEAT=11`,
with the JIT off and on; each compiles with 0 refused functions and `FLETVM_JIT_LEAKS=1` reports nothing. These three
examples run few passes, so their times are small. On the same VM and build, `dispatch.flet` gives 166 / 1.1 ms and
`exceptions.flet` 222 / 3.2 ms. Before these changes, a function holding one of the cases they cover stayed on the
interpreter.

## Run one

From Git Bash, at the repository root. Build FletVm natively once (the path of the binary is printed by frog, under
`$FROG_HOME/cache/native/<hash>/program.exe`), then compile an example to bytecode and run it:

```bash
cd Tools/FletVm
export PATH="$PWD/.frog/native/_project/fletvm_jit:$PWD/.frog/native/_project/fletvm_tier:$PATH"
out=$(mktemp -d)   # outside the repository
frog build --bytecode Host/jit/examples/nullable.flet -o "$out"/nullable.fletbc
# Builds FletVm natively (about a minute the first time) and runs the example; `ls -t` finds the binary afterwards:
FLETVM_TIER=off FLETVM_FILE="$out"/nullable.fletbc frog run --native main.flet
exe=$(ls -t "${FROG_HOME:-$HOME/.frog}"/cache/native/*/program* | head -1)

# JIT on (the default), with what it compiled and what it refused:
FLETVM_TIER=off FLETVM_JIT_VERBOSE=2 FLETVM_FILE="$out"/nullable.fletbc "$exe"
# The interpreter alone, for comparison:
FLETVM_JIT=off FLETVM_TIER=off FLETVM_FILE="$out"/nullable.fletbc "$exe"
# Timing: five runs in one process, each prints `#fletvm-time <ms>`:
FLETVM_TIER=off FLETVM_REPEAT=5 FLETVM_FILE="$out"/nullable.fletbc "$exe"
```

## Switches

| Variable | Effect |
|---|---|
| `FLETVM_JIT=off` | the interpreter only |
| `FLETVM_JIT_VERBOSE=1` | how many functions were compiled, in how long |
| `FLETVM_JIT_VERBOSE=2` | also why each refused function stays on the interpreter |
| `FLETVM_JIT_VERBOSE=3` | also the bytecode of each refused function |
| `FLETVM_JIT_DUMP=1` | the IR and the machine code of each compiled function |
| `FLETVM_JIT_INLINE=off` | no inlining of small callees |
| `FLETVM_JIT_SCALARS=off` | no scalar replacement: every object is allocated |
| `FLETVM_JIT_VIEWS=off` | every slice is copied |
| `FLETVM_JIT_LEAKS=1` | lists, objects and strings the JIT made and did not free |
| `FLETVM_TIER=off` | no native C tier in front of the JIT (bench the JIT alone) |

## How each feature is kept native

- **Nullable scalars** (`TierEmitter.nullableKindOf`, kind 800000 + the scalar's kind): `[present, value]`, like an
  enum of two variants. A null or a value checked as `Int?` is wrapped (MakeEnum), a check as `Int` unwraps it (the
  JIT bails out to the interpreter on a null, which reports the error), `== null` / `!= null` test the variant.
- **`ref` parameters** (`localRefKind` 900000 + local × 4 + kind, `paramRefKind` 910000 + parameter × 4 + kind):
  copy in, copy out. The caller passes the local's value; the callee returns the value it ends with after its
  result; the caller stores it back. A store to that local while its reference is on the stack is refused.
- **Results** (`resultKindOf`, kind 820000 + code(A) × 8 + code(B)): `[variant, A's value, B's value]`, or
  `[variant, value]` when A and B are the same type. Ok and Err take their type from the check or the Return after
  them; a payload is taken from the side the check after it names (the JIT bails out on the other variant). The
  String of the variant not taken is let go (its place holds a null otherwise).
- **Closures** (`closureKindOf`, kind 2000000 + a code of the signature; cells 2100000 + kind): a captured local lives
  in a cell (a list of one value). A closure is a list of one element: the lambda's id, then its cells, which it holds
  a reference of. A lambda takes the closure as its first argument and reads and writes its upvalues through it. A
  call of a function value calls the dispatcher of its signature, written after the module's functions, which
  compares the id with each compiled lambda of that signature (it bails out on another). Lambdas taking up to three
  Int, Float or Bool parameters, with any of those or Void as the result, capturing locals of the function that makes
  them.
- **Scalar replacement** (`replace_objects` in `fletvm_jit.c`, after inlining): the vregs an object goes through (the
  list of one element it is made as, the locals it is stored in, its struct copies) form a group. When every
  definition of the group is that allocation, a copy of the group or null, and every use is a copy, a retain or
  release, the load of its data or the one append that fills it, and the data is read and written at fields only,
  the fields live in vregs and the allocation goes away. Vregs joined by a copy of the reference share their fields
  (a new object put in one of them needs the others dead); a struct copy (CopyValue) is a new object whose fields are
  copied register to register. The object still takes its identity, so objects made later are numbered the same. An
  object passed to a call that is not inlined, stored in a list, compared by identity or returned stays allocated.
- **Interfaces and lists of objects** (`interfaceKindOf`: 3000 + the interface's id, like an object; `objectListKind`
  4100000 + the elements' kind): a list of objects holds a reference of each (it releases them when freed); reading
  an element takes a reference of its own. An object becomes a value of an interface when it is checked as one or
  added to a list of them: the JIT writes its class in the object's tag (pseudo-op 214). A method called through the
  interface goes to the dispatcher of that interface's method, a function written after the module's functions
  (`writeInterfaceDispatcher`), which reads the tag (215), compares it with each class the JIT keeps that implements
  the interface and calls that class's compiled method (inlined when small); it bails out on another class. Methods
  taking scalars, supported objects and interface values by value, with scalar or Void results. All implementations
  have to agree on the signature. Object lists support append, indexed reads and writes, iteration,
  length, slicing and `clear`. Slices own their own slots and keep each referenced object alive. Set
  `FLETVM_JIT_LEAKS=1` to report leftover lists and `FLETVM_JIT_BAILS=1` to report runtime fallback to the interpreter.
- **Exceptions** (`errorKind` 720000: a list holding the code and the message, op 220): a `throw` in a try region
  jumps to its catch with the Error alone on the stack. One out of any try region leaves the Error pending
  (`jit_error`) and returns a value of nothing (a function returning an Int, a Float, a Bool or Void). After a call to
  a function that may do that (or a dynamic call), a caller with a local handler takes the Error and goes to the
  catch. Without a local handler, a scalar or Void caller drops its temporary values and returns with the Error
  pending. Ref parameters and multi-value returns still use interpreter fallback on this path. An Error left at
  the boundary of `fletvm_jit_call` also triggers fallback so the interpreter reports the original message and place.
  A try inside another stays on the interpreter.
- **Slices as views** (`replace_views` in `fletvm_jit.c`, after scalar replacement): a slice of step 1 that is only
  read at indices and measured, through the vregs it is copied to, after it is made in the same block, with nothing
  that could change or free the list sliced in between (no store, append, call or release), is never made: two
  helpers give its first position and its length (the identity is still taken), a constant index is checked against
  the length inline, another through `jit_view_index`, and the read goes to the list sliced.
