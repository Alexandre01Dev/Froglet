// deque, Rust: `std::collections::VecDeque<i64>`, the standard library's growable ring buffer, pushed and popped
// at both ends.

use std::collections::VecDeque;

pub fn kernel(iterations: i64) -> i64 {
    let mut queue: VecDeque<i64> = VecDeque::new();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        queue.push_back(index);
        if index % 3 == 0 {
            queue.push_front(index * 2);
        }
        if queue.len() > 64 {
            let front = queue.pop_front().expect("a front value");
            let back = queue.pop_back().expect("a back value");
            checksum += front - back % 7;
        }
    }
    while let Some(value) = queue.pop_front() {
        checksum += value;
    }
    checksum
}
