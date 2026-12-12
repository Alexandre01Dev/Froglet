// priority-queue, Rust: `std::collections::BinaryHeap` of entries holding the `f64` priority (Froglet's priority is
// a Float), a sequence number that breaks ties first in first out as Froglet's queue does, and the item. The heap is
// a max-heap, so the entry's `Ord` (through `f64::total_cmp`) is reversed to pop the lowest priority first.

use std::cmp::Ordering;
use std::collections::BinaryHeap;

struct Entry {
    priority: f64,
    sequence: i64,
    item: i64,
}

impl Ord for Entry {
    fn cmp(&self, other: &Self) -> Ordering {
        other.priority.total_cmp(&self.priority).then_with(|| other.sequence.cmp(&self.sequence))
    }
}

impl PartialOrd for Entry {
    fn partial_cmp(&self, other: &Self) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}

impl PartialEq for Entry {
    fn eq(&self, other: &Self) -> bool {
        self.cmp(other) == Ordering::Equal
    }
}

impl Eq for Entry {}

pub fn kernel(iterations: i64) -> i64 {
    let mut queue: BinaryHeap<Entry> = BinaryHeap::new();
    let mut sequence: i64 = 0;
    let mut checksum: i64 = 0;
    let mut seed: i64 = 12345;
    for index in 0..iterations {
        seed = (seed * 1103515245 + 12345) % 2147483648;
        queue.push(Entry { priority: (seed % 1000) as f64, sequence, item: index });
        sequence += 1;
        if queue.len() > 128 {
            checksum += queue.pop().expect("a lowest entry").item;
        }
    }
    while let Some(entry) = queue.pop() {
        checksum += entry.item % 1000;
    }
    checksum
}
