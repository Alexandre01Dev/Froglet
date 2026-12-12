// optional, Rust: `Option<i64>` for `Int?`, consumed with `unwrap_or` for `??` and `is_some` for the null test.

fn lookup(index: i64) -> Option<i64> {
    if index % 3 == 0 {
        return None;
    }
    Some(index % 97)
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let found = lookup(index);
        checksum += found.unwrap_or(5);
        if found.is_some() {
            checksum += 1;
        }
    }
    checksum
}
