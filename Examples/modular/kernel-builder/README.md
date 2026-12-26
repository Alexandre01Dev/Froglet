# A verified local operation

Run `frog run example.score` to print `42`. Change `40` to `50` to take
the other branch and print `50`. `frog lower example.score` shows the
generated function and its single argument. `frog doc score.fgram --declarations`
shows which rule depends on the extension without running it.

The project grants `score.kernel` permission to run `extend` in the
restricted VM. Its answer defines `score.bonus(value: Expression): Expression`.
The compiler replays the steps through the public
[Builder](../kernels/froglet.kernel/BUILDER.md) and verifies all paths before
installing any operations. The resulting function runs in the user's program.
Its `Int` argument is evaluated once, even when several steps use `input`.

Use `name=builder1 Int …` or `name=builder1 Bool …` with single spaces.
The result type is checked on every reachable return. By default an operation
takes one `Int`. Use `args:()` for no arguments: `bonus=builder1 Int args:() int:42 return`
is invoked as `score.bonus` in the grammar. `input` and `arg:0` are invalid
in that definition. To accept one to eight `Int` or `Bool` arguments, put
`args:` followed by comma-separated types after the result type. For example:

```
bonus=builder1 Int args:Int,Bool,Int arg:1 branch:skip input arg:2 add return mark:skip input return
```

In the grammar, `score.bonus(core.number(value), core.true, 7)` now adds 7.
With `core.false` it returns the first value unchanged. The generated call
evaluates all arguments once in order, even those skipped by a branch.
Each definition may contain up to 64 steps:

| Steps | Meaning |
|---|---|
| `input`, `arg:2` | Push the first argument or the argument at a zero-based index. |
| `int:-5`, `true`, `false` | Push a signed 32-bit decimal literal or a Boolean. |
| `add`, `subtract`, `multiply` | Consume two integers in push order. Arithmetic checks for overflow. `input int:2 subtract` computes the first argument minus two. |
| `less`, `lessOrEqual`, `greater`, `greaterOrEqual` | Compare two integers in push order and push a Boolean. |
| `equal`, `not` | Compare two integers or two Booleans for equality, or invert one Boolean. Use `equal not` for inequality. |
| `Int:x`, `Bool:y`, `load:x`, `store:y` | Declare a zero-initialized local, read it or write it. |
| `mark:L`, `jump:L`, `branch:L` | Mark a label, jump, or jump if the top Boolean is false. |
| `try`, `catch`, `end`, `throw` | Protect a region and pass an integer to its handler. |
| `return` | Return exactly one value. |

Local and label names identify Builder handles. Only the Builder generates
Froglet text. Calls, imports, raw bytecode and arbitrary source are unavailable.
The extension's existing limits apply to all definitions and aliases together,
including the 16-line limit. A bad definition rejects the entire answer.
The extension VM's instruction budget applies to `extend`. A loop in the
generated function runs under the same conditions as a loop in user code.
