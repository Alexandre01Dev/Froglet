pub enum Size { Small, Big }
pub struct Spot { pub row: i32, pub seat: i32 }
pub struct Frog { name: String }
impl Frog {
    pub fn new(name: &str) -> Frog { Frog { name: name.to_string() } }
    pub fn greet(&self) -> String { format!("hi {}", self.name) }
}
pub fn make() -> Frog { Frog::new("bob") }
pub fn size(_frog: &Frog) -> Size { Size::Big }
pub fn seat(spot: Spot) -> i32 { spot.seat }
