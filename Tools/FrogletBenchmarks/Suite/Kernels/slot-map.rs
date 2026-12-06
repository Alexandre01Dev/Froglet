// slot-map, Rust: the standard library has no slot map (the `slotmap` crate is the usual one), so this is the one a
// Rust programmer writes: dense values in `Vec`s, per-slot generations, a free list, swap-remove. Handles pack the
// generation above the slot, as Froglet's do.

const VACANT: i32 = -1;
const RETIRED: i32 = -2;

#[derive(Default)]
struct SlotMap {
    values: Vec<i64>,
    slot_of_value: Vec<usize>,
    generations: Vec<u32>,
    dense: Vec<i32>,
    next_free: Vec<Option<usize>>,
    free_head: Option<usize>,
}

impl SlotMap {
    fn insert(&mut self, value: i64) -> i64 {
        let slot = match self.free_head {
            Some(slot) => {
                self.free_head = self.next_free[slot];
                slot
            }
            None => {
                self.generations.push(1);
                self.dense.push(VACANT);
                self.next_free.push(None);
                self.generations.len() - 1
            }
        };
        self.dense[slot] = self.values.len() as i32;
        self.values.push(value);
        self.slot_of_value.push(slot);
        (i64::from(self.generations[slot]) << 32) | slot as i64
    }

    fn resolve(&self, handle: i64) -> Option<usize> {
        if handle <= 0 {
            return None;
        }
        let slot = (handle & 0xFFFF_FFFF) as usize;
        let generation = (handle >> 32) as u32;
        match (self.generations.get(slot), self.dense.get(slot)) {
            (Some(&found), Some(&position)) if found == generation && position >= 0 => Some(slot),
            _ => None,
        }
    }

    fn get(&self, handle: i64) -> Option<i64> {
        self.resolve(handle).map(|slot| self.values[self.dense[slot] as usize])
    }

    fn remove(&mut self, handle: i64) {
        let Some(slot) = self.resolve(handle) else { return };
        let position = self.dense[slot] as usize;
        self.values.swap_remove(position);
        self.slot_of_value.swap_remove(position);
        if position < self.values.len() {
            let moved = self.slot_of_value[position];
            self.dense[moved] = position as i32;
        }
        if self.generations[slot] == 0x7FFF_FFFF {
            self.dense[slot] = RETIRED;
            return;
        }
        self.generations[slot] += 1;
        self.dense[slot] = VACANT;
        self.next_free[slot] = self.free_head;
        self.free_head = Some(slot);
    }

    fn len(&self) -> usize {
        self.values.len()
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut slots = SlotMap::default();
    let mut handles: Vec<i64> = Vec::new();
    let mut oldest = 0;
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        handles.push(slots.insert(index));
        let probe = handles[((index * 7) % handles.len() as i64) as usize];
        if let Some(value) = slots.get(probe) {
            checksum += value;
        }
        if slots.len() > 1024 {
            slots.remove(handles[oldest]);
            oldest += 1;
        }
    }
    for value in &slots.values {
        checksum += value;
    }
    checksum + slots.len() as i64
}
