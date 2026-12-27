pub struct Reading {
    pub values: [i64; 3],
    pub name: String,
}

pub enum Entry {
    Reading(Reading),
    Missing,
}

pub enum Count {
    Number(i64),
    Text(String),
}

struct Guard<F: Fn()> { run: F }
impl<F: Fn()> Drop for Guard<F> {
    fn drop(&mut self) { (self.run)(); }
}

pub fn reading(get: impl Fn() -> Reading) {
    let _guard = Guard { run: || {
        let r = get();
        println!("reading {:?}, {} bytes", r.values, r.name.len());
    }};
    panic!("leaving reading");
}

pub fn entry(get: impl Fn() -> Entry) {
    let _guard = Guard { run: || println!("missing {}", matches!(get(), Entry::Missing)) };
    panic!("leaving entry");
}

pub fn count(get: impl Fn() -> Count) {
    let _guard = Guard { run: || println!("zero {}", matches!(get(), Count::Number(0))) };
    panic!("leaving count");
}
