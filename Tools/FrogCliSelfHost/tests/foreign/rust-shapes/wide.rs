//! Every shape a Rust developer is likely to write.
use std::borrow::Cow;
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet, VecDeque};
use std::error::Error;
use std::fmt;
use std::rc::Rc;
use std::sync::{Arc, Mutex};

pub const LIMIT: i64 = 1 << 20;
pub const NAME: &str = "wide \"quoted\" $5";
pub const RATIO: f32 = 0.5;
pub const ON: bool = true;
pub static VERSION: &str = "1.2";

// Numbers.
pub fn widths(a: i8, b: u8, c: i16, d: u16, e: i32, f: u32, g: i64, h: u64, i: isize, j: usize) -> i64 {
    a as i64 + b as i64 + c as i64 + d as i64 + e as i64 + f as i64 + g + h as i64 + i as i64 + j as i64
}
pub fn big() -> u64 { u64::MAX }
pub fn fits() -> u64 { 7 }
pub fn huge() -> i128 { 1 }
pub fn half(x: f32) -> f32 { x / 2.0 }
pub fn letter(c: char) -> char { c.to_ascii_uppercase() }

// Texts.
pub fn shout(text: &str) -> String { text.to_uppercase() }
pub fn own(text: String) -> String { text + "!" }
pub fn part(text: &str) -> &str { text.trim() }
pub fn cow(text: &str) -> Cow<'_, str> { Cow::Borrowed(text) }
pub fn name() -> &'static str { "static" }
pub fn maybe(text: Option<&str>) -> Option<String> { text.map(|t| t.to_string()) }
pub fn change(text: &mut String) { text.push_str(" changed"); }

// Collections.
pub fn nested(rows: Vec<Vec<i32>>) -> Vec<Vec<i32>> { rows.into_iter().rev().collect() }
pub fn lengths(words: &[String]) -> Vec<usize> { words.iter().map(|w| w.len()).collect() }
pub fn joined(words: &[&str]) -> String { words.join("-") }
pub fn index(words: Vec<String>) -> HashMap<String, Vec<usize>> {
    let mut map: HashMap<String, Vec<usize>> = HashMap::new();
    for (k, word) in words.into_iter().enumerate() { map.entry(word).or_default().push(k); }
    map
}
pub fn sorted(map: BTreeMap<String, i32>) -> Vec<(String, i32)> { map.into_iter().collect() }
pub fn unique(values: &HashSet<i32>) -> BTreeSet<i32> { values.iter().copied().collect() }
pub fn queue(values: VecDeque<i32>) -> VecDeque<i32> { values }
pub fn fixed(v: [f64; 3]) -> [f64; 3] { [v[2], v[1], v[0]] }
pub fn double_in_place(values: &mut [i32]) { for v in values { *v *= 2; } }
pub fn bump(value: &mut i32) { *value += 1; }
pub fn pair(p: (i32, String)) -> (String, i32) { (p.1, p.0) }
pub fn gaps(values: Vec<Option<i32>>) -> usize { values.iter().filter(|v| v.is_none()).count() }
pub fn bytes(data: &[u8]) -> Vec<u8> { data.iter().map(|b| b ^ 1).collect() }
pub fn evens(limit: u32) -> impl Iterator<Item = u32> { (0..limit).step_by(2) }

// Errors.
#[derive(Debug)]
pub enum Problem { Missing, Code(i32), Named { name: String, at: usize } }
impl fmt::Display for Problem {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result { write!(f, "a problem: {:?}", self) }
}
impl Error for Problem {}
pub fn fails(kind: i32) -> Result<i32, Problem> {
    match kind { 0 => Ok(1), 1 => Err(Problem::Missing), 2 => Err(Problem::Code(5)), _ => Err(Problem::Named { name: "x".into(), at: 3 }) }
}
pub fn boxed(ok: bool) -> Result<String, Box<dyn Error>> { if ok { Ok("fine".into()) } else { Err(Box::new(Problem::Missing)) } }
pub fn texty(ok: bool) -> Result<(), String> { if ok { Ok(()) } else { Err("not today".to_string()) } }
pub fn read(path: &str) -> std::io::Result<String> { std::fs::read_to_string(path) }

// Structs.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct Item { pub name: String, pub tags: Vec<String>, pub price: Option<f64>, pub size: Size }
/// `on` is a word of Froglet.
#[allow(non_camel_case_types)]
pub enum Switch { on, off }
pub fn flip(switch: Switch) -> Switch { match switch { Switch::on => Switch::off, Switch::off => Switch::on } }

#[derive(Clone, Debug, Default, PartialEq)]
pub enum Size { #[default] Small, Large(u32) }
pub struct Meters(pub f64);
pub fn raise(item: Item, by: f64) -> Item { Item { price: item.price.map(|p| p + by), ..item } }
pub fn cheapest(items: &[Item]) -> Option<&Item> { items.iter().min_by(|a, b| a.price.partial_cmp(&b.price).unwrap()) }
pub fn far(m: Meters) -> Meters { Meters(m.0 * 2.0) }

// Functions.
pub fn map_all(values: Vec<i32>, f: impl Fn(i32) -> i32) -> Vec<i32> { values.into_iter().map(f).collect() }
pub fn each(count: i32, mut f: impl FnMut(i32)) { for k in 0..count { f(k); } }
pub fn once(f: Box<dyn FnOnce(String) -> usize>) -> usize { f("grenouille".to_string()) }
pub fn find(words: &[String], test: &dyn Fn(&str) -> bool) -> Option<String> { words.iter().find(|w| test(w)).cloned() }

// Objects.
/// A shelf of items.
pub struct Shelf { items: Vec<Item>, pub label: String }
impl Shelf {
    pub const MAX: usize = 3;
    pub fn new(label: &str) -> Self { Shelf { items: Vec::new(), label: label.to_string() } }
    pub fn with(mut self, item: Item) -> Self { self.items.push(item); self }
    pub fn open(path: &str) -> Result<Shelf, Problem> { if path.is_empty() { Err(Problem::Missing) } else { Ok(Shelf::new(path)) } }
    pub fn add(&mut self, item: Item) -> Result<usize, Problem> {
        if self.items.len() >= Self::MAX { return Err(Problem::Code(self.items.len() as i32)); }
        self.items.push(item);
        Ok(self.items.len())
    }
    pub fn first(&self) -> Option<&Item> { self.items.first() }
    pub fn len(&self) -> usize { self.items.len() }
    pub fn names(&self) -> Vec<&str> { self.items.iter().map(|i| i.name.as_str()).collect() }
    pub fn merge(&mut self, other: &Shelf) { self.items.extend(other.items.iter().cloned()); }
    pub fn count(shelves: &[Shelf]) -> usize { shelves.len() }
}
impl fmt::Display for Shelf { fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result { write!(f, "{} ({})", self.label, self.items.len()) } }
pub struct Shared { inner: Arc<Mutex<i32>> }
impl Shared {
    pub fn new() -> Shared { Shared { inner: Arc::new(Mutex::new(0)) } }
    pub fn add(&self, by: i32) -> i32 { let mut v = self.inner.lock().unwrap(); *v += by; *v }
}
pub fn rc() -> Rc<i32> { Rc::new(3) }

// Not for Froglet.
pub fn generic<T: Clone>(value: T) -> T { value.clone() }
pub async fn later() -> i32 { 1 }
pub unsafe fn danger(p: *const i32) -> i32 { unsafe { *p } }
pub struct Borrowed<'a> { pub text: &'a str }
pub fn borrow<'a>(text: &'a str) -> Borrowed<'a> { Borrowed { text } }
pub trait Speak { fn speak(&self) -> String; }
pub fn say(who: &dyn Speak) -> String { who.speak() }
#[cfg(test)]
mod tests { #[test] fn it_works() {} }
#[cfg(target_os = "windows")]
pub fn only_windows() {}
pub fn many(texts: Vec<&str>) -> usize { texts.len() }
pub fn dearest<'a>(items: &[&'a Item]) -> usize { items.len() }
pub fn total(values: impl IntoIterator<Item = i32>) -> i32 { values.into_iter().sum() }
pub fn greet(who: impl Into<String>) -> String { format!("hello {}", who.into()) }
pub fn size_of(text: impl AsRef<str>) -> usize { text.as_ref().len() }
pub fn parent(path: &std::path::Path) -> Option<std::path::PathBuf> { path.parent().map(|p| p.to_path_buf()) }
pub fn show<T: std::fmt::Display>(value: T) -> String { format!("<{}>", value) }
#[cfg(any(unix, windows))]
pub fn somewhere() -> bool { true }
#[cfg(all(target_os = "macos", not(test)))]
pub fn on_a_mac() -> bool { cfg!(target_os = "macos") }
pub const TINY: f64 = 1.5e-3;
