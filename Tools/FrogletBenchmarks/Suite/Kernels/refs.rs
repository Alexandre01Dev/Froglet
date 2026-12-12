// refs, Rust: `bump` takes `&mut i64`, the borrow that is Rust's `ref` parameter.

fn bump(value: &mut i64, amount: i64) {
    *value += amount;
}

pub fn kernel(iterations: i64) -> i64 {
    let mut total: i64 = 0;
    let mut count: i64 = 0;
    for index in 0..iterations {
        bump(&mut total, index % 97);
        bump(&mut count, 1);
    }
    total + count
}
