# A local kernel for each language

Run `frog run main.flet` here. The program includes both languages in one process.

| Expression | Result | Reason |
|---|---:|---|
| `c.increment(2147483647)` | -2147483648 | Mini-C wraps signed addition at 32 bits. |
| `go.increment(2147483647)` | 2147483648 | Mini-Go uses Froglet `Int` addition. |
| `json.parse("2147483648").int` | 2147483648 | `std.json` still reads wide integers. |
| `c.count(40)` | 42 | `goto` repeats a write through `p` and returns `x`. |
| `go.shared(41)` | 42 | A write through `s` changes `a`. |
| `go.extend(40)` | 42 | A zero-length view still has capacity two. |
| `original[1]` | 41 | Froglet list slicing copies the elements. |

## Choose the operations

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

## Scope of the examples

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

Run `frog test kernels_test.flet` here, or from the repository root run
`FROG=/path/to/frog bash Tools/FletSelfHost/tests/local_kernels.sh` to also
compare the imports, the refused jump and the example output.
