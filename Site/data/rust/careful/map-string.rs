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
use std::collections::HashMap; use std::fmt::Write;
fn kernel(n: i64) -> i64 { let mut t: HashMap<String, i64, B> = HashMap::default(); let mut key = String::new();
  for i in 0..n { key.clear(); write!(key, "k{}", i % 256).unwrap(); let a = i % 7; if let Some(x) = t.get_mut(key.as_str()) { *x += a } else { t.insert(key.clone(), a); } }
  let mut c = 0i64; for (k, v) in &t { c += v * k.len() as i64 } c + t.len() as i64 }
