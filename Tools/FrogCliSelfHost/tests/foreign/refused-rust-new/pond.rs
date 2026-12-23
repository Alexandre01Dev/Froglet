pub struct Pond { frogs: Vec<String> }
impl Pond {
    pub fn new() -> Self { Pond { frogs: vec![] } }
    pub fn with_frog(name: &str) -> Self { Pond { frogs: vec![name.to_string()] } }
    pub fn count(&self) -> usize { self.frogs.len() }
}

pub struct Frog { name: String }
impl Frog {
    pub fn new(name: &str) -> Frog { Frog { name: name.to_string() } }
    pub fn name(&self) -> String { self.name.clone() }
}

/// One whose `new` may fail keeps it.
pub struct Port { number: u16 }
impl Port {
    pub fn new(text: &str) -> Result<Port, std::num::ParseIntError> { Ok(Port { number: text.parse()? }) }
    pub fn number(&self) -> u16 { self.number }
}
