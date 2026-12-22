//! Shapes.

/// A square.
pub struct Square {
    pub side: f64,
}

/// How many sides a shape of this name has.
pub fn sides(name: &str) -> Option<u32> { None }

pub fn area(square: Square) -> f64 { square.side * square.side }
