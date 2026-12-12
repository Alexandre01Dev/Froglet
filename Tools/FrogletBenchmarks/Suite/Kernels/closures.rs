// closures, Rust: `apply` takes a `&dyn Fn`, Rust's type-erased function value, as Froglet's function type is; the
// loop-local capture is a fresh `move` closure per iteration and the accumulator an `FnMut` borrowing `total`. No
// closure escapes, so all of them live on the stack, as the optimised C has them, and rustc may inline them.

fn apply(f: &dyn Fn(i64) -> i64, value: i64) -> i64 {
    f(value)
}

pub fn kernel(iterations: i64) -> i64 {
    let mut total: i64 = 0;
    let mut accumulate = |amount: i64| -> i64 {
        total += amount;
        total
    };
    let triple = |x: i64| -> i64 { x * 3 };
    for index in 0..iterations {
        let bias = index % 5;
        let shift = move |x: i64| -> i64 { x + bias };
        accumulate(apply(&shift, apply(&triple, index % 97)));
    }
    total
}
