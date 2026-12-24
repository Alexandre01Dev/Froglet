use crate::circle::Circle;
/// The volume of a cube.
pub fn volume(side: f64) -> f64 { side * side * side }
/// A cylinder, on a circle of the crate.
pub fn cylinder(base: &Circle, height: f64) -> f64 { base.area() * height }
