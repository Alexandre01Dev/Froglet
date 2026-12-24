//! Called from several workers at once.
pub fn squares(n: i64) -> i64 {
    (1..=n).map(|k| k * k).sum()
}

pub fn fails(n: i64) -> i64 {
    if n == 100 { panic!("not a hundred") }
    n
}
