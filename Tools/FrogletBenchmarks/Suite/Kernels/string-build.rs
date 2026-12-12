// string-build, Rust: one `String` grown by `+=`, each digit formatted into a fresh `String` by `to_string` as
// `str` formats one. A Rust `String` is mutable, so `+=` appends in place and `clear` keeps the buffer — what the
// idiomatic C does — where Froglet and C# copy the whole line into a new string on every step.

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    let mut line = String::new();
    for index in 0..iterations {
        line += &(index % 10).to_string();
        if line.len() >= 64 {
            checksum += line.find('9').map_or(-1, |position| position as i64) + line.len() as i64;
            line.clear();
        }
    }
    checksum + line.len() as i64
}
