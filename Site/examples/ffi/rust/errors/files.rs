use std::error::Error;
use std::fmt;

#[derive(Debug)]
pub enum Problem { Missing, Code(i32), Named { name: String, at: usize } }

impl fmt::Display for Problem {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result { write!(f, "a problem: {:?}", self) }
}
impl Error for Problem {}

pub fn fails(kind: i32) -> Result<i32, Problem> {
    match kind {
        0 => Ok(1),
        1 => Err(Problem::Missing),
        2 => Err(Problem::Code(5)),
        _ => Err(Problem::Named { name: "x".into(), at: 3 }),
    }
}

pub fn read(path: &str) -> std::io::Result<String> { std::fs::read_to_string(path) }
