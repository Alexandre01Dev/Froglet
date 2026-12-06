// calls, Rust: the same doubly recursive fib. With overflow checks on, every `+` and `-` is checked as Froglet's are.

fn fib(n: i64) -> i64 {
    if n < 2 {
        return n;
    }
    fib(n - 1) + fib(n - 2)
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        checksum += fib(10 + index % 8);
    }
    checksum
}
