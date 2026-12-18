# Build a recursive data type (an expression tree)

An enum case can hold the enum itself, `Add(Expr, Expr)`, with no `Box` or `indirect`; a recursive function walks it with `match`. Listing every case keeps a new case from being ignored.

Output:
```text
-10
Add(Num(2), Mul(Num(3), Neg(Num(4))))
```

Not: `Add(Box<Expr>, Box<Expr>)` — refused with `FLET1214: Unknown type 'Box'.`; not `indirect enum Expr` — refused with `FLET1101: Expected ';' or a line break between statements.`; not `_ => 0` standing in for the `Neg` arm — prints `2` instead of `-10`

Keywords: recursive enum, tree, AST, expression tree, indirect enum, Box, algebraic data type
