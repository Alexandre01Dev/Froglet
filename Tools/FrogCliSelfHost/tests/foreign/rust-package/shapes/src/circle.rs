/// A round one.
pub struct Circle { pub(crate) r: f64 }
impl Circle {
    pub fn new(r: f64) -> Self { Circle { r } }
    pub fn area(&self) -> f64 { 3.0 * self.r * self.r }
}
#[allow(dead_code)]
pub fn hidden() {}
