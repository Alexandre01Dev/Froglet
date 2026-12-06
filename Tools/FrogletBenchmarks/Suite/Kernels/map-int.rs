// map-int, Rust: a `HashMap<i64, i64>` with the default hasher, updated through the entry API (one lookup per
// update, where Froglet's containsKey, read and write make three).

use std::collections::HashMap;

pub fn kernel(iterations: i64) -> i64 {
    let mut counts: HashMap<i64, i64> = HashMap::new();
    for index in 0..iterations {
        let key = (index * 7) % 1024;
        *counts.entry(key).or_insert(0) += 1;
    }
    let mut checksum: i64 = 0;
    for (key, count) in &counts {
        checksum += key * count;
    }
    checksum + counts.len() as i64
}
