# A local kernel for each language

Run `frog run main.flet` here. Four grammars share [the same `+` operator](froglet.kernel/sum.fgram)
in one process. Each chooses its own `kernel.add`.

| Expression | Result | Reason |
|---|---:|---|
| `c.increment(2147483647)` | -2147483648 | Mini-C wraps signed addition at 32 bits. |
| `go.increment(2147483647)` | 2147483648 | Mini-Go uses Froglet `Int` addition. |
| `classroom.suivant(2147483647)` | 100 | The French classroom language caps scores. |
| `algebra.render(expression)` | `(x + (2 * x))` | The formula keeps its operators and variables. |
| `algebra.evaluate(expression, {"x": 14})` | 42 | The caller supplies a value for `x`. |
| `maximum + 1` | 2147483648 | Froglet keeps its own integer addition. |
| `json.parse("2147483648").int` | 2147483648 | `std.json` still reads wide integers. |
| `c.count(40)` | 42 | `goto` repeats a write through `p` and returns `x`. |
| `go.shared(41)` | 42 | A write through `s` changes `a`. |
| `go.extend(40)` | 42 | A zero-length view still has capacity two. |
| `original[1]` | 41 | Froglet list slicing copies the elements. |

## Choose the operations

To look up a language's operations, signatures and declared targets from a
Froglet program, see [Inspect a language kernel](froglet.kernel/README.md).

Copy [froglet.kernel](froglet.kernel) inside a project. It is a folder of grammar
pieces and ordinary Froglet libraries. `kernel` is a local operation name.
For example, a grammar with an `Atom` rule can add `Sum` with:

```fgram
include "froglet.kernel/sum.fgram"
include "froglet.kernel/int32.fgram"
```

The shared operator calls `kernel.add(left, right)`. Replace the second include
with `froglet.kernel/native-int.fgram` to use `core.add`, or supply your own `operations kernel`
block. Including both definitions in one grammar is a duplicate declaration.
Each `from` path starts beside the declaring piece. `frog lower math.minic`
shows calls to `int32.flet` and `pointer.flet`; `frog lower math.minigo` includes
only `slice.flet`. Both kernels can define `load` and `store` with different arities.
The host can also explicitly include the libraries, as [the tests](kernels_test.flet) do.
To share the same syntax and two kernels across projects, see
[installing language packages](../kernel-packages/README.md).

## Classroom scores

The [classroom grammar](classroom.fgram) reads French keywords. For example,
[math.classe](math.classe) defines a function that awards seven points in two steps:

```text
fonction bonus de points
    renvoie points + 5 + 2
fin
```

`frog lower math.classe` shows two calls to `add` from [capped.flet](froglet.kernel/capped.flet).
Each call checks that both scores are nonnegative, then compares the second score with
the remaining room before adding. This avoids overflow even for the largest Froglet `Int`.
`bonus(92)` gives 99; `bonus(94)` gives 100. The limit belongs to this library.
The grammar accepts one parameter per function, integer literals, names and sums.

## Symbolic arithmetic

[math.algebra](math.algebra) defines `linear = x + 2 * x;` and `shifted = (x + 1) * -y;`.
`frog lower math.algebra` shows how each formula becomes a function that builds a
recursive Froglet [Term](froglet.kernel/symbolic.flet). The [grammar](algebra.fgram)
uses products as the atoms of the shared sum. [Its operations](froglet.kernel/symbolic.fgram)
build numbers, variables, sums and products. Negation composes existing operations:

```fgram
negate(value: Expression): Expression = kernel.multiply(kernel.number(core.negate(1)), value)
```

The host can render one tree and evaluate it with different bindings:

```flet
include "math.algebra" as formulas;
include "froglet.kernel/symbolic.flet" as algebra;
var expression = formulas.linear();
print(algebra.render(expression));               // (x + (2 * x))
print(algebra.evaluate(expression, {"x": 14}));  // 42
print(algebra.evaluate(expression, {"x": 50}));  // 150
```

Evaluation uses Froglet integers and raises `MissingVariable` for an unbound name.
The tree preserves grouping and operands; there is no simplification pass.

## Mini-C and Mini-Go

- [Mini-C](minic.fgram) accepts one integer parameter, aliases of its address,
  loads, stores, addition and returns. Its wrapping rule is a choice for this
  dialect; ISO C leaves signed overflow undefined. `Pointer<Int>` holds a managed
  cell without raw addresses, pointer arithmetic or manual memory management.
- The first `goto` enters a loop with a local program counter. Each labelled block
  ends with `goto` or `return`; `if (a < b) goto label;` can jump earlier.
  The grammar binds labels per function, including forward references.
  `frog lower refused/cross-function.minic` should report FLW1101.
- [Mini-Go](minigo.fgram) accepts one integer parameter and explicit semicolons.
  Its `[]int{…}` literals and two-index slices use `Slice<T>` views. Indexing checks
  length; reslicing checks capacity. The backing list must keep its size.
  The grammar omits `append`, three-index slicing and nil slices.

## Verify isolation

Run `frog test kernels_test.flet` here. From the repository root,
`FROG=/path/to/frog bash Tools/FletSelfHost/tests/local_kernels.sh` also checks
the imports of all four modules, the refused jump and the example output. It runs
the same program again in a temporary copy with a single edit: `const limit = 75;`
in `capped.flet`. Only the classroom result may change, from 100 to 75.
