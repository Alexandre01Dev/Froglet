use std::hash::{BuildHasherDefault, Hasher};
#[derive(Default, Clone, Copy)] pub struct Fx(u64);
impl Fx { #[inline] fn add(&mut self, w: u64) { self.0 = (self.0.rotate_left(5) ^ w).wrapping_mul(0x517cc1b727220a95); } }
impl Hasher for Fx {
  #[inline] fn write(&mut self, mut b: &[u8]) { while b.len() >= 8 { self.add(u64::from_le_bytes(b[..8].try_into().unwrap())); b = &b[8..]; } for &x in b { self.add(x as u64); } }
  #[inline] fn write_u8(&mut self, i: u8) { self.add(i as u64) }
  #[inline] fn write_i64(&mut self, i: i64) { self.add(i as u64) }
  #[inline] fn write_u64(&mut self, i: u64) { self.add(i) }
  #[inline] fn finish(&self) -> u64 { self.0.rotate_left(26) }
}
type B = BuildHasherDefault<Fx>;
// map-int, Rust: a `HashMap<i64, i64>` with the default hasher, updated through the entry API (one lookup per
// update, where Froglet's containsKey, read and write make three).

use std::collections::HashMap;

pub fn kernel(iterations: i64) -> i64 {
    let mut counts: HashMap<i64, i64, B> = HashMap::default();
    for index in 0..iterations {
        let key = (index * 7) % 1024;
        *counts.entry(key).or_insert(0) += 1;
    }
    let mut checksum: i64 = 0;
    for (key, count) in &counts {
        checksum += key * count;
    }
    checksum + counts.len() as i64
}
