// dispatch, Rust: a trait and two structs in a `Vec<Box<dyn Shape>>`, every call through the vtable.

trait Shape {
    fn area(&self) -> i64;
}

struct Square {
    side: i64,
}

impl Shape for Square {
    fn area(&self) -> i64 {
        self.side * self.side
    }
}

struct Rect {
    width: i64,
    height: i64,
}

impl Shape for Rect {
    fn area(&self) -> i64 {
        self.width * self.height
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut shapes: Vec<Box<dyn Shape>> = Vec::new();
    for index in 0..64 {
        if index % 2 == 0 {
            shapes.push(Box::new(Square { side: index % 13 }));
        } else {
            shapes.push(Box::new(Rect { width: index % 7, height: index % 11 }));
        }
    }
    let mut checksum: i64 = 0;
    let passes = iterations / 64;
    for _ in 0..passes {
        for shape in &shapes {
            checksum += shape.area();
        }
    }
    checksum
}
