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
// set-int, Rust: a `HashSet<i64>` with the standard library's default hasher (SipHash-1-3, randomly keyed).

use std::collections::HashSet;

pub fn kernel(iterations: i64) -> i64 {
    let mut seen: HashSet<i64, B> = HashSet::default();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let value = (index * 7919) % 4096;
        if seen.insert(value) {
            checksum += value;
        }
        if seen.contains(&(value / 2)) {
            checksum += 1;
        }
        if index % 5 == 0 {
            seen.remove(&((index * 31) % 4096));
        }
    }
    for value in &seen {
        checksum += value;
    }
    checksum + seen.len() as i64
}
