// persistent-map, Rust: the standard library has no persistent map (the `im` crate has one, which the suite cannot
// fetch offline), so this is a small hash array mapped trie of `i64` keys and values, nodes shared through `Rc`,
// `set` and `remove` copying the path, the key hashed by MurmurHash3's finaliser as in the hand-written C.

use std::rc::Rc;

#[derive(Clone)]
enum Slot {
    Entry(i64, i64),
    Child(Rc<Node>),
}

struct Node {
    bitmap: u32,
    slots: Vec<Slot>,
}

enum Removal {
    Absent,
    Emptied,
    Replaced(Node),
}

fn hash_of(key: i64) -> u32 {
    let mut hash = key as u64;
    hash ^= hash >> 33;
    hash = hash.wrapping_mul(0xff51_afd7_ed55_8ccd);
    hash ^= hash >> 33;
    hash as u32
}

fn bit_of(hash: u32, shift: u32) -> u32 {
    1 << ((hash >> shift) & 31)
}

fn position_of(bitmap: u32, bit: u32) -> usize {
    (bitmap & (bit - 1)).count_ones() as usize
}

fn pair(first: (i64, i64, u32), second: (i64, i64, u32), shift: u32) -> Node {
    let first_bit = bit_of(first.2, shift);
    let second_bit = bit_of(second.2, shift);
    if first_bit == second_bit {
        return Node { bitmap: first_bit, slots: vec![Slot::Child(Rc::new(pair(first, second, shift + 5)))] };
    }
    let (low, high) = if first_bit < second_bit { (first, second) } else { (second, first) };
    Node { bitmap: first_bit | second_bit, slots: vec![Slot::Entry(low.0, low.1), Slot::Entry(high.0, high.1)] }
}

impl Node {
    /// The node with the key bound, and whether the key is new.
    fn set(&self, key: i64, value: i64, hash: u32, shift: u32) -> (Node, bool) {
        let bit = bit_of(hash, shift);
        let position = position_of(self.bitmap, bit);
        if self.bitmap & bit == 0 {
            let mut slots = Vec::with_capacity(self.slots.len() + 1);
            slots.extend_from_slice(&self.slots[..position]);
            slots.push(Slot::Entry(key, value));
            slots.extend_from_slice(&self.slots[position..]);
            return (Node { bitmap: self.bitmap | bit, slots }, true);
        }
        let mut slots = self.slots.clone();
        let added = match &self.slots[position] {
            Slot::Child(child) => {
                let (replaced, added) = child.set(key, value, hash, shift + 5);
                slots[position] = Slot::Child(Rc::new(replaced));
                added
            }
            Slot::Entry(existing, _) if *existing == key => {
                slots[position] = Slot::Entry(key, value);
                false
            }
            Slot::Entry(existing, old) => {
                let moved = (*existing, *old, hash_of(*existing));
                slots[position] = Slot::Child(Rc::new(pair(moved, (key, value, hash), shift + 5)));
                true
            }
        };
        (Node { bitmap: self.bitmap, slots }, added)
    }

    fn get(&self, key: i64) -> Option<i64> {
        let hash = hash_of(key);
        let mut node = self;
        let mut shift = 0;
        loop {
            let bit = bit_of(hash, shift);
            if node.bitmap & bit == 0 {
                return None;
            }
            match &node.slots[position_of(node.bitmap, bit)] {
                Slot::Entry(existing, value) => return if *existing == key { Some(*value) } else { None },
                Slot::Child(child) => node = child,
            }
            shift += 5;
        }
    }

    fn without(&self, position: usize, bit: u32) -> Removal {
        if self.slots.len() == 1 {
            return Removal::Emptied;
        }
        let mut slots = Vec::with_capacity(self.slots.len() - 1);
        slots.extend_from_slice(&self.slots[..position]);
        slots.extend_from_slice(&self.slots[position + 1..]);
        Removal::Replaced(Node { bitmap: self.bitmap & !bit, slots })
    }

    fn remove(&self, key: i64, hash: u32, shift: u32) -> Removal {
        let bit = bit_of(hash, shift);
        if self.bitmap & bit == 0 {
            return Removal::Absent;
        }
        let position = position_of(self.bitmap, bit);
        match &self.slots[position] {
            Slot::Entry(existing, _) if *existing == key => self.without(position, bit),
            Slot::Entry(..) => Removal::Absent,
            Slot::Child(child) => match child.remove(key, hash, shift + 5) {
                Removal::Absent => Removal::Absent,
                Removal::Emptied => self.without(position, bit),
                Removal::Replaced(replaced) => {
                    let mut slots = self.slots.clone();
                    slots[position] = Slot::Child(Rc::new(replaced));
                    Removal::Replaced(Node { bitmap: self.bitmap, slots })
                }
            },
        }
    }
}

#[derive(Clone, Default)]
struct PersistentMap {
    root: Option<Rc<Node>>,
    count: usize,
}

impl PersistentMap {
    fn set(&self, key: i64, value: i64) -> PersistentMap {
        let hash = hash_of(key);
        match &self.root {
            None => PersistentMap {
                root: Some(Rc::new(Node { bitmap: bit_of(hash, 0), slots: vec![Slot::Entry(key, value)] })),
                count: 1,
            },
            Some(root) => {
                let (node, added) = root.set(key, value, hash, 0);
                PersistentMap { root: Some(Rc::new(node)), count: self.count + usize::from(added) }
            }
        }
    }

    fn get(&self, key: i64) -> Option<i64> {
        self.root.as_ref().and_then(|root| root.get(key))
    }

    fn remove(&self, key: i64) -> PersistentMap {
        let Some(root) = &self.root else { return self.clone() };
        match root.remove(key, hash_of(key), 0) {
            Removal::Absent => self.clone(),
            Removal::Emptied => PersistentMap { root: None, count: self.count - 1 },
            Removal::Replaced(node) => PersistentMap { root: Some(Rc::new(node)), count: self.count - 1 },
        }
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut current = PersistentMap::default();
    let mut saved = current.clone();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let key = (index * 7919) % 2048;
        current = current.set(key, index);
        checksum += current.get((index * 31) % 2048).unwrap_or(0);
        checksum += saved.get(key).unwrap_or(0);
        if index % 4 == 0 {
            current = current.remove((index * 13) % 2048);
        }
        if index % 64 == 0 {
            saved = current.clone();
        }
    }
    checksum + current.count as i64
}
