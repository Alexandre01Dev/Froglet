# Pass an error up to the caller with ?

`half(n)?` gives the `Ok` value, or returns the `Err` from the enclosing function at once. It only works in a function whose declared return type is a `Result` with the same error type.

Output:
```text
Ok(3) Err(3 is odd) Err(7 is odd)
```

Not: `?` inside `fun eighth(n: Int): Int` — refused with `FLET1268: Postfix '?' requires an enclosing function with an explicit Result<T, E> return type.`; not `quarter(n)?` inside a function returning `Result<Bool, Int>` — refused with `FLET1269: Cannot propagate error type 'String' into enclosing Result error type 'Int'.`; not turning the first `Err` into `0` and carrying on — prints `Ok(3) Err(3 is odd) Ok(0)` instead of `Ok(3) Err(3 is odd) Err(7 is odd)`

Keywords: ?, try operator, error propagation, early return, rethrow, Rust ?, monadic bind
