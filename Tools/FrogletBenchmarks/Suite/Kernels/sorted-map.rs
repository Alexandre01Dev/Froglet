// sorted-map, Rust: `std::collections::BTreeMap<i64, i64>`, the standard library's ordered map (a B-tree); the
// floor is `range(..=probe).next_back()`, and the final walk is in key order.

use std::collections::BTreeMap;

pub fn kernel(iterations: i64) -> i64 {
    let mut scores: BTreeMap<i64, i64> = BTreeMap::new();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let key = (index * 7919) % 4096;
        scores.insert(key, index);
        checksum += scores.get(&((index * 31) % 4096)).copied().unwrap_or(0);
        checksum += scores.range(..=(index * 13) % 4096).next_back().map_or(-1, |(floor, _)| *floor);
        if index % 3 == 0 {
            scores.remove(&((index * 17) % 4096));
        }
    }
    for (key, value) in &scores {
        checksum += key * value;
    }
    checksum
}
