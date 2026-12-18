# Combine two functions into one

A function can take functions and return a new one; here `compose(first, then)` runs `first`, then `then`. Getting the order backwards still compiles and gives another number.

Output:
```text
12
```

Not: `f.andThen(g)` — refused with `FLET1213: Undefined native method 'andThen'.`; not `first(then(x))` — prints `11` instead of `12`

Keywords: compose, function composition, andThen, pipe, chaining, higher-order function
