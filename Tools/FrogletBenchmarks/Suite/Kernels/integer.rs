// integer, Rust: the same loop over `i64`. With overflow checks on, the `+=` and `*` are checked as Froglet's are.

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        checksum += (index % 97) * 3;
    }
    checksum
}
