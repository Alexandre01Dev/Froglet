//! Functions of the program that Rust calls: when it gives them back, what it does when one fails, and what it prints.
use std::cell::Cell;

thread_local! { static OPEN: Cell<i64> = const { Cell::new(0) }; }

/// Counts those that are not gone.
pub struct File { name: String }
impl File {
    pub fn new(name: String) -> File { OPEN.set(OPEN.get() + 1); File { name } }
    pub fn name(&self) -> String { self.name.clone() }
}
impl Drop for File { fn drop(&mut self) { OPEN.set(OPEN.get() - 1); } }
pub fn files_open() -> i64 { OPEN.get() }

/// One that does something when it goes is an object, whatever it shows.
pub struct Lock { pub name: String }
pub fn lock(name: &str) -> Lock { OPEN.set(OPEN.get() + 1); Lock { name: name.into() } }
impl Drop for Lock { fn drop(&mut self) { OPEN.set(OPEN.get() - 1); } }

pub struct Button { f: Box<dyn Fn() -> i64> }
impl Button {
    pub fn new(f: Box<dyn Fn() -> i64>) -> Button { Button { f } }
    pub fn click(&self) -> i64 { (self.f)() }
    pub fn set_action(&mut self, f: impl Fn() -> i64 + 'static) { self.f = Box::new(f); }
}
pub fn add_all(numbers: &[i64], f: impl Fn(i64) -> i64) -> i64 { numbers.iter().map(|n| f(*n)).sum() }
pub fn set_each<F>(numbers: Vec<i64>, f: F) -> i64 where F: Fn(i64) -> i64 + Copy { let twice = move |n| f(f(n)); numbers.into_iter().map(twice).sum() }
pub fn register<F: 'static>(f: F) -> i64 where F: Fn() -> i64 { let kept: Box<dyn Fn() -> i64> = Box::new(f); kept() + kept() }
pub fn each_mut(count: i64, f: &mut dyn FnMut(i64)) { for k in 0..count { f(k); } }

/// Runs `cleanup` when it goes, whatever happened.
struct Guard<F: Fn(i64) -> i64> { cleanup: F }
impl<F: Fn(i64) -> i64> Drop for Guard<F> {
    fn drop(&mut self) { println!("the cleanup gave {}", (self.cleanup)(7)); }
}
pub fn with_cleanup(work: impl Fn(i64), cleanup: impl Fn(i64) -> i64) {
    let _guard = Guard { cleanup };
    for k in 0..3 { work(k); }
}
pub fn panics(cleanup: impl Fn(i64) -> i64) {
    let _guard = Guard { cleanup };
    panic!("on purpose");
}

/// Tells when it goes.
pub struct Thing { name: String, gone: Box<dyn Fn(String)> }
impl Thing {
    pub fn new(name: String, gone: Box<dyn Fn(String)>) -> Thing { Thing { name, gone } }
    pub fn name(&self) -> String { self.name.clone() }
}
impl Drop for Thing { fn drop(&mut self) { (self.gone)(self.name.clone()) } }

/// Parts of a line.
pub fn dot(name: &str) { print!("{name}. "); }
pub fn dots(f: impl Fn()) { print!("before, "); f(); print!("after. "); }
