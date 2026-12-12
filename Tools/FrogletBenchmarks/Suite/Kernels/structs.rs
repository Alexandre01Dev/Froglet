// structs, Rust: a `Copy` struct with a `&mut self` method, copied on assignment and moved by value into `moved`,
// which takes it as `mut` and returns it: Rust's own value semantics, as the Froglet struct's.

#[derive(Clone, Copy, Default)]
struct Vec2 {
    x: i64,
    y: i64,
}

impl Vec2 {
    fn translate(&mut self, dx: i64, dy: i64) {
        self.x += dx;
        self.y += dy;
    }
}

fn moved(mut value: Vec2) -> Vec2 {
    value.translate(1, 2);
    value
}

pub fn kernel(iterations: i64) -> i64 {
    let mut position = Vec2::default();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let mut copy = position;
        copy.translate(index % 3, 1);
        position = moved(copy);
        if position.x > 10000 {
            position.x = 0;
        }
        if position.y > 10000 {
            position.y = 0;
        }
        checksum += position.x + position.y;
    }
    checksum
}
