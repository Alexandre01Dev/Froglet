//! Plane geometry.
use std::collections::HashMap;
use std::fmt;

/// How many sides a square has.
pub const SIDES: u32 = 4;

/// A point of the plane.
#[derive(Debug, Clone, PartialEq)]
pub struct Point {
    pub x: f64,
    pub y: f64,
}

/// What can go wrong.
#[derive(Debug)]
pub enum ShapeError {
    Negative(f64),
    Empty,
}

/// The area of a rectangle.
pub fn area(width: f64, height: f64) -> Result<f64, ShapeError> {
    if width < 0.0 {
        return Err(ShapeError::Negative(width));
    }
    Ok(width * height)
}

/// The middle of some points, or none without a point.
pub fn centroid(points: &[Point]) -> Option<Point> {
    if points.is_empty() {
        return None;
    }
    let n = points.len() as f64;
    Some(Point { x: points.iter().map(|p| p.x).sum::<f64>() / n, y: points.iter().map(|p| p.y).sum::<f64>() / n })
}

/// How many times each word is written.
pub fn words(text: &str) -> HashMap<String, usize> {
    let mut counts = HashMap::new();
    for word in text.split_whitespace() {
        *counts.entry(word.to_string()).or_insert(0) += 1;
    }
    counts
}

pub fn parse(text: &str) -> Result<i64, std::num::ParseIntError> {
    text.parse()
}

pub fn double(values: &mut Vec<i32>) {
    for value in values.iter_mut() {
        *value *= 2;
    }
    values.push(0);
}

pub fn apply(values: &[f64], f: impl Fn(f64) -> f64) -> Vec<f64> {
    values.iter().map(|v| f(*v)).collect()
}

pub fn min_max(values: &[f64]) -> (f64, f64) {
    values.iter().fold((f64::MAX, f64::MIN), |(low, high), v| (low.min(*v), high.max(*v)))
}

pub fn at(values: &[i64], index: usize) -> i64 {
    values[index]
}

/// A counter with a name.
pub struct Counter {
    count: i64,
    pub label: String,
}

impl Counter {
    /// Starts at `start`.
    pub fn new(start: i64) -> Self {
        Counter { count: start, label: String::from("counter") }
    }
    /// Adds `by`, and gives the new count.
    pub fn bump(&mut self, by: i64) -> i64 {
        self.count += by;
        self.count
    }
    pub fn value(&self) -> i64 {
        self.count
    }
    /// Takes the other counter's count: nothing is left of it.
    pub fn absorb(&mut self, other: Counter) {
        self.count += other.count;
    }
    pub fn each(&self, f: &dyn Fn(i64)) {
        for k in 0..self.count {
            f(k);
        }
    }
}

impl Drop for Counter {
    fn drop(&mut self) {
        println!("  ({} is let go at {})", self.label, self.count);
    }
}
