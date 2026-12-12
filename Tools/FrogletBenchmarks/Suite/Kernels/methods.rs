// methods, Rust: a struct with `&mut self` methods; the one long-lived instance is a local on the stack, where
// Froglet and C# allocate it once.

struct Counter {
    value: i64,
    steps: i64,
}

impl Counter {
    fn new() -> Self {
        Counter { value: 0, steps: 0 }
    }

    fn add(&mut self, amount: i64) -> i64 {
        self.value = self.value + amount;
        self.steps = self.steps + 1;
        self.value
    }

    fn reset(&mut self) {
        self.value = 0;
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut counter = Counter::new();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        counter.add(index % 97);
        if counter.value > 100000 {
            checksum += counter.value;
            counter.reset();
        }
    }
    checksum + counter.value + counter.steps
}
