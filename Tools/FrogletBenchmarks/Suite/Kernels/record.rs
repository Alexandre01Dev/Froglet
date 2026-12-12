// record, Rust: the record is a `Copy` struct (`Tagged`, since `Box` is taken in Rust) and `with` is struct update
// syntax (`..base`). A Rust struct is a value, so both live on the stack; Froglet and C# allocate both.

#[derive(Clone, Copy)]
struct Tagged {
    value: i64,
    tag: i64,
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let item = Tagged { value: index % 97, tag: index % 7 };
        let moved = Tagged { value: item.value + 1, ..item };
        checksum += item.value + moved.value + moved.tag;
    }
    checksum
}
