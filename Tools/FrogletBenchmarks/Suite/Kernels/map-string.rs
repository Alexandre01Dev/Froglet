// map-string, Rust: a `HashMap<String, i64>` keyed by a `String` formatted per update, updated through the entry
// API, which takes the key by value: a fresh `String` per update, as Froglet builds one.

use std::collections::HashMap;

pub fn kernel(iterations: i64) -> i64 {
    let mut totals: HashMap<String, i64> = HashMap::new();
    for index in 0..iterations {
        let key = format!("k{}", index % 256);
        let amount = index % 7;
        totals.entry(key).and_modify(|total| *total += amount).or_insert(amount);
    }
    let mut checksum: i64 = 0;
    for (key, total) in &totals {
        checksum += total * key.len() as i64;
    }
    checksum + totals.len() as i64
}
