// control, Rust: a range `for` with `continue`, an inner `(0..10).step_by(3)` with `break`, a `match` on the
// remainder and an `if` expression.

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for i in 0..iterations {
        if i % 11 == 0 {
            continue;
        }
        let bucket: i64 = match i % 4 {
            0 => 3,
            1 => 5,
            2 => 7,
            _ => 11,
        };
        checksum += if i % 2 == 0 { bucket } else { 0 - bucket };
        for j in (0..10).step_by(3) {
            if j > 6 {
                break;
            }
            checksum += j;
        }
    }
    checksum
}
