// objects, Rust: a struct with a constructor and a method. The two values never escape, so they live on the
// stack, which is what a Rust programmer writes; Froglet and C# allocate both.

struct Vector {
    x: i64,
    y: i64,
}

impl Vector {
    fn new(x: i64, y: i64) -> Self {
        Vector { x, y }
    }

    fn dot(&self, other: &Vector) -> i64 {
        self.x * other.x + self.y * other.y
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let a = Vector::new(index % 97, index % 13);
        let b = Vector::new(index % 7, 3);
        checksum += a.dot(&b);
    }
    checksum
}
