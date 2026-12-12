// slices, Rust: `&values[start..start + 32]` is a borrowed view into the `Vec`, which is what a Rust slice is, so
// nothing is copied (the optimised C's pointer and length); Froglet and C# copy the window into a new list.

pub fn kernel(iterations: i64) -> i64 {
    let mut values: Vec<i64> = Vec::new();
    for index in 0..64 {
        values.push(index * 3 % 17);
    }
    let mut checksum: i64 = 0;
    for pass in 0..iterations {
        let start = (pass % 16) as usize;
        let window = &values[start..start + 32];
        checksum += window[0] + window[window.len() - 1] + window.len() as i64;
    }
    checksum
}
