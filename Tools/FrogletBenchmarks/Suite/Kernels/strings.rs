// strings, Rust: `format!` builds each string on the heap, as Froglet's concatenation and interpolation do.

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let name = format!("frog{}", index % 1000);
        let label = format!("{}:{}", name, index % 7);
        checksum += label.len() as i64;
        if label.contains('7') {
            checksum += 1;
        }
    }
    checksum
}
