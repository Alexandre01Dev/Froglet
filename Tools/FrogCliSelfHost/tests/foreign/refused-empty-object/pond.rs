pub struct Pond { name: String }
/// Digs one.
pub fn dig(name: &str) -> Pond { Pond { name: name.to_string() } }
impl Pond {
    pub fn name(&self) -> String { self.name.clone() }
    pub fn deepest() -> i32 { 9 }
}
pub struct River { }
impl River { pub fn new() -> Self { River { } } pub fn length(&self) -> i32 { 3 } pub fn longest() -> i32 { 100 } }
