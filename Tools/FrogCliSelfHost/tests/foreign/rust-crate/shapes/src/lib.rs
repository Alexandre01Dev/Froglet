//! Shapes measured in inches, given in centimetres.
mod area;
use crate::area::square;

/// The area of a square whose side is in inches.
pub fn square_area(side: f64) -> f64 {
    square(units::from_inches(side))
}

/// A square that remembers its side.
pub struct Square { side: f64 }

impl Square {
    pub fn new(side: f64) -> Self { Square { side } }
    pub fn grow(&mut self, by: f64) { self.side += by; }
    pub fn area(&self) -> f64 { square_area(self.side) }
}
