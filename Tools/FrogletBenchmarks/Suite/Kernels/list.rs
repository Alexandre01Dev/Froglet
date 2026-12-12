// list, Rust: a `Vec<i64>` grown by `push` from empty, rewritten through its indices (bounds-checked, as Froglet's
// are), then iterated.

pub fn kernel(iterations: i64) -> i64 {
    let mut values: Vec<i64> = Vec::new();
    for index in 0..iterations {
        values.push(index % 97);
    }
    for position in 0..values.len() {
        values[position] = values[position] * 3;
    }
    let mut checksum: i64 = 0;
    for value in &values {
        checksum += value;
    }
    checksum
}
