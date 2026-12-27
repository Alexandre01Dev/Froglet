use std::sync::Mutex;

type Read = Box<dyn Fn(i64) -> i64 + Send>;
static SAVED: Mutex<Vec<Read>> = Mutex::new(Vec::new());

pub fn remember(f: impl Fn(i64) -> i64 + Copy + Send + 'static) {
    let copy = f;
    SAVED.lock().unwrap().push(Box::new(move |x| f(x) + copy(x)));
}

pub fn previous(index: usize) -> i64 {
    SAVED.lock().unwrap()[index](2)
}

pub fn split<F: Copy + 'static>(f: F) -> i64 where F: Fn(i64) -> i64 { f(1) }
pub fn late<F>(f: F) -> i64 where F: Copy + 'static, F: Fn(i64) -> i64 { f(2) }
pub fn borrowed<F: Fn(i64) -> i64 + Copy>(f: Box<F>) -> i64 { f(3) }
pub fn boxed<F: Fn(i64) -> i64 + Copy + 'static>(f: Box<F>) -> i64 { (*f)(4) }
pub fn by_ref<F: Fn(i64) -> i64 + Copy + 'static>(f: &F) -> i64 { (*f)(5) }
pub fn cloned(f: impl Fn(i64) -> i64 + Clone + 'static) -> i64 { f.clone()(6) }
pub fn both<F: Fn(i64) -> i64 + Copy + 'static>(a: F, b: F) -> i64 { a(3) - b(2) }
pub fn mixed<F>(a: &F, b: Box<F>) -> i64 where F: Fn(i64) -> i64 { a(4) - b(1) }
pub fn together<F: Fn(i64) -> i64 + Clone + 'static>(a: F, b: F) -> i64 { a.clone()(5) - b(6) }
pub fn on_other_thread(f: impl Fn(i64) -> i64 + Send + 'static) {
    std::thread::spawn(move || drop(f)).join().unwrap();
}
pub fn never(f: impl Fn(i64) -> i64 + Copy + 'static, n: u8) -> i64 { f(i64::from(n)) }
pub fn clear() { SAVED.lock().unwrap().clear(); }

// Each getter runs after the public text has been converted. Several
// complete records precede the failure in the iterator case.
pub struct View<'a> {
    pub text: &'a str,
    fail: bool,
}

impl<'a> View<'a> {
    pub fn length(&self) -> usize {
        if self.fail { panic!("getter"); }
        self.text.len()
    }
}

pub fn broken_view(text: &str) -> View<'_> {
    View { text, fail: true }
}

pub fn broken_rows(text: &str) -> impl Iterator<Item = View<'_>> {
    (0..5).map(move |i| View { text, fail: i == 4 })
}
