// set-int, Rust: a `HashSet<i64>` with the standard library's default hasher (SipHash-1-3, randomly keyed).

use std::collections::HashSet;

pub fn kernel(iterations: i64) -> i64 {
    let mut seen: HashSet<i64> = HashSet::new();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let value = (index * 7919) % 4096;
        if seen.insert(value) {
            checksum += value;
        }
        if seen.contains(&(value / 2)) {
            checksum += 1;
        }
        if index % 5 == 0 {
            seen.remove(&((index * 31) % 4096));
        }
    }
    for value in &seen {
        checksum += value;
    }
    checksum + seen.len() as i64
}
