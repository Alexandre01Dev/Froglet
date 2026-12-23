//! A crate as they are written: its files, and what it offers of them.
mod circle;
pub mod solid;
pub use circle::Circle;
pub use solid::*;
use std::fmt;

/// The area of a square.
pub fn area(side: f64) -> f64 { side * side }
pub fn unit() -> Circle { Circle::new(1.0) }
/// The larger of two circles.
pub fn larger<'a>(first: &'a Circle, second: &'a Circle) -> f64 { first.area().max(second.area()) }

impl fmt::Display for Circle {
    fn fmt(&self, to: &mut fmt::Formatter) -> fmt::Result { write!(to, "a circle of {:.1}", self.area()) }
}
