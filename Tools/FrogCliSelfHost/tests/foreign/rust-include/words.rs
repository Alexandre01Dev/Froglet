//! Words of a text.
use std::collections::HashMap;

/// A word and how many times it is written.
pub struct Count {
    pub word: String,
    pub times: usize,
}

/// The words written most, the most frequent first.
pub fn most_used(text: &str, how_many: usize) -> Vec<Count> {
    let mut times: HashMap<String, usize> = HashMap::new();
    for word in text.split_whitespace() {
        *times.entry(word.to_lowercase()).or_insert(0) += 1;
    }
    let mut counts: Vec<Count> = times.into_iter().map(|(word, times)| Count { word, times }).collect();
    counts.sort_by(|a, b| b.times.cmp(&a.times).then(a.word.cmp(&b.word)));
    counts.truncate(how_many);
    counts
}

/// The number a text starts with, or the error of Rust's own parser.
pub fn first_number(text: &str) -> Result<i64, std::num::ParseIntError> {
    text.split_whitespace().next().unwrap_or("").parse()
}
