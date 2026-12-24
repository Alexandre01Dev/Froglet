//! What this program needs of the crate, in one function: the crate's own is generic.
use tiny_words::{largest, words};

/// The length of the longest word of `text`.
pub fn longest(text: &str) -> usize {
    largest(&words(text).map(|word| word.text().len()).collect::<Vec<_>>())
}
