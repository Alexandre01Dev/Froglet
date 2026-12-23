/// Something that tells when it is let go.
pub struct Thing {
    name: String,
    gone: Box<dyn Fn(String)>,
}

impl Thing {
    pub fn new(name: String, gone: Box<dyn Fn(String)>) -> Thing {
        Thing { name, gone }
    }
    pub fn name(&self) -> String {
        self.name.clone()
    }
}

impl Drop for Thing {
    fn drop(&mut self) {
        (self.gone)(self.name.clone())
    }
}
