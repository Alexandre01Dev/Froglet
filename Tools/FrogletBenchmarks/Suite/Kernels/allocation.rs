// allocation, Rust: the record and its `with` copy are a `Copy` struct and struct update syntax, values on the
// stack; the list of three is a `vec!`, a heap allocation per iteration as Froglet's list is.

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
        let items = vec![item.value, moved.value, moved.tag];
        checksum += items[0] + items[1] + items[2];
    }
    checksum
}
