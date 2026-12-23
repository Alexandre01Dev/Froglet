use std::fmt::Write;
use regex::Regex;
use shape::Side;
#[cfg(feature = "none")]
use serde::Serialize;

mod shape { pub enum Side { Left } }

pub fn has_word(text: &str) -> bool {
    Regex::new("[a-z]+").unwrap().is_match(text)
}
