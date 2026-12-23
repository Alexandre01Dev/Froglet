//! A Rust program on a Froglet library that holds Rust: two copies of Rust's library, which know nothing of each other.
fn main() -> Result<(), sea::Error> {
    println!("{} {} {}", sea::tide(0.0)?, sea::words_of("one two  three")?, sea::distance(3, 10)?);
    std::panic::set_hook(Box::new(|_| {}));
    println!("a panic of its own: {}", std::panic::catch_unwind(|| panic!("mine")).is_err());
    Ok(())
}
