# Run several statements in a match arm

An arm that needs statements takes a block, but a block does not yield a value: use the `match` as a statement and `return` from each block. A block that forgets its `return` fails at run time.

Output:
```text
printed hello
sum 6
```

Not: `return match (job) { ... }` with a block arm that ends in the value `"printed ${line}"` — refused with `FLET1102: Expected an expression, found 'var'.`; not a block arm that prints instead of returning — fails at run time with `FLET2006: Function 'run' expects return type 'String', but returned 'Null'.`

Keywords: match block, multi-line arm, switch statement, when block, match expression, return from match
