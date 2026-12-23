//! Books: what an ordinary Rust file offers.
use std::time::Duration;

/// A book.
#[derive(Debug, Clone, PartialEq)]
pub struct Book { title: String, price: f64 }

impl Book {
    pub fn new(title: &str, price: f64) -> Book { Book { title: title.into(), price } }
    pub fn price(&self) -> f64 { self.price }
}

pub fn total(books: &[Book]) -> f64 { books.iter().map(|b| b.price).sum() }
pub fn merge(a: Vec<Book>, b: Vec<Book>) -> Vec<Book> { a.into_iter().chain(b).collect() }
pub fn cheapest(books: &[Book]) -> Option<&Book> { books.first() }
pub fn same(a: &Book, b: Option<&Book>) -> bool { Some(a) == b }
pub fn each(count: usize, say: impl Fn(&Book)) { for _ in 0..count { say(&Book::new("a", 1.0)) } }
pub fn reading_time(pages: u64) -> Duration { Duration::from_secs(pages * 90) }
pub fn pairs() -> Vec<(String, i32)> { vec![("a".into(), 1)] }
pub fn count_if<F>(values: &[i32], keep: F) -> usize where F: Fn(i32) -> bool { values.iter().filter(|v| keep(**v)).count() }
