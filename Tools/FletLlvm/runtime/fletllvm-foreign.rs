// What the shim of a program's Rust files is written with (Tools/FletSelfHost/Foreign/RustPlan.flet), over the functions of
// fletllvm-foreign.h: `Take` reads a value of the program, `Give` makes one. A type of the program's file that has no
// implementation is an error of rustc at the function that names it, so that nothing crosses as another type than its own.
//
// A panic never leaves a function of the shim: it becomes an Error of the program, whose code is "Panic".
#![allow(dead_code)]

use std::any::Any;
use std::cell::{Ref, RefCell, RefMut};
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet, VecDeque};
use std::ffi::{c_char, c_void, CString};
use std::hash::Hash;
use std::io::Write;
use std::panic::{catch_unwind, resume_unwind, AssertUnwindSafe};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Value {
    bits: u64,
    kind: u8,
    auxiliary: u8,
    variant: u16,
}

#[repr(C)]
pub struct Call {
    module: *mut c_void,
    status: *mut c_void,
    name: *const c_char,
    lent: *mut c_void,
    outer: *mut Call,
    uses: [*mut c_void; 4],
    used: i32,
    stays: i32,
}
// The size fletllvm-foreign.h says.
const _: () = assert!(size_of::<*mut c_void>() != 8 || size_of::<Call>() == 80);

type Release = Option<unsafe extern "C" fn(*mut c_void)>;

unsafe extern "C" {
    fn flet_begin(call: *mut Call, module: *mut c_void, status: *mut c_void, name: *const c_char) -> *mut Call;
    fn flet_end(call: *mut Call);
    fn flet_failed(call: *const Call) -> bool;
    fn flet_fail(call: *mut Call, code: *const c_char, message: *const c_char);
    fn flet_to_int(call: *mut Call, value: *const Value, letter: c_char) -> i64;
    fn flet_to_real(call: *mut Call, value: *const Value) -> f64;
    fn flet_to_single(call: *mut Call, value: *const Value) -> f32;
    fn flet_to_bool(call: *mut Call, value: *const Value) -> bool;
    fn flet_to_bytes(call: *mut Call, value: *const Value, length: *mut usize) -> *const u8;
    fn flet_is_null(value: *const Value) -> bool;
    fn flet_is_record(call: *mut Call, value: *const Value, record: i32) -> bool;
    fn flet_is_variant(call: *mut Call, value: *const Value, enumeration: i32) -> i32;
    fn flet_field(record: *const Value, index: i32) -> Value;
    fn flet_count(call: *mut Call, list: *const Value) -> usize;
    fn flet_item(call: *mut Call, list: *const Value, index: i64) -> Value;
    fn flet_next_entry(call: *mut Call, map: *const Value, at: *mut i64, key: *mut Value, value: *mut Value) -> bool;
    fn flet_set_items(call: *mut Call, set: *const Value) -> Value;
    fn flet_refill_list(call: *mut Call, list: *const Value, items: *mut Value, count: i64);
    fn flet_load_ref(call: *mut Call, reference: *const Value) -> Value;
    fn flet_store_ref(call: *mut Call, reference: *const Value, value: *mut Value);
    fn flet_drop(value: *mut Value);
    fn flet_hold_value(value: *const Value) -> Value;
    fn flet_collection_state(value: *const Value, version: *mut i32) -> i64;
    fn flet_fail_changed(call: *mut Call, value: *const Value);
    fn flet_give_null(to: *mut Value);
    fn flet_give_bool(to: *mut Value, value: bool);
    fn flet_give_int(to: *mut Value, value: i64);
    fn flet_give_unsigned(call: *mut Call, to: *mut Value, value: u64);
    fn flet_give_real(to: *mut Value, value: f64);
    fn flet_give_bytes(call: *mut Call, to: *mut Value, text: *const u8, length: usize);
    fn flet_give_list(call: *mut Call, to: *mut Value, items: *mut Value, count: i64);
    fn flet_give_set(call: *mut Call, to: *mut Value, items: *mut Value, count: i64);
    fn flet_give_map(call: *mut Call, to: *mut Value, pairs: *mut Value, count: i64);
    fn flet_give_record(call: *mut Call, to: *mut Value, record: i32, fields: *mut Value, count: i32);
    fn flet_give_variant(call: *mut Call, to: *mut Value, enumeration: i32, variant: i32, parts: *mut Value, count: i32);
    fn flet_give_error(call: *mut Call, to: *mut Value, code: *const c_char, message: *const c_char);
    fn flet_give_held(call: *mut Call, to: *mut Value, class: i32, address: *mut c_void, release: Release);
    fn flet_give_loose(call: *mut Call, to: *mut Value, address: *mut c_void, release: Release);
    fn flet_to_held(call: *mut Call, value: *const Value, class: i32) -> *mut c_void;
    fn flet_hold_callback(call: *mut Call, function: *const Value) -> *mut c_void;
    fn flet_copy_callback(call: *mut Call, function: *const Value, registration: *mut Registration) -> *mut c_void;
    fn flet_cancel_registration(registration: *mut Registration);
    fn flet_forget(kept: *mut c_void);
    fn flet_release_forgotten();
    fn flet_enter(kept: *mut c_void, call: *mut Call, name: *const c_char) -> *mut Call;
    fn flet_call_back(call: *mut Call, kept: *mut c_void, given: *mut Value, count: i32, back: *mut Value);
    fn flet_leave(call: *mut Call, back: *mut Value);
    fn flet_take_error(call: *mut Call, error: *mut Value) -> bool;
    fn flet_throw(call: *mut Call, error: *mut Value);
}

/// The call failed: its status says how.
pub struct Failed;
pub type Taken<T> = Result<T, Failed>;

pub struct Here(*mut Call);

impl Here {
    fn after<T>(&self, value: T) -> Taken<T> {
        if unsafe { flet_failed(self.0) } { Err(Failed) } else { Ok(value) }
    }

    pub fn fail(&self, code: &str, message: &str) -> Failed {
        let (code, message) = (text(code), text(message));
        unsafe { flet_fail(self.0, code.as_ptr(), message.as_ptr()) };
        Failed
    }
}

/// A C text; one that holds a zero byte is cut there.
fn text(value: &str) -> CString {
    CString::new(value.split('\0').next().unwrap_or("")).unwrap_or_default()
}

pub fn null() -> Value {
    let mut value = Value { bits: 0, kind: 0, auxiliary: 0, variant: 0 };
    unsafe { flet_give_null(&mut value) };
    value
}

/// One reference owned by this conversion. Keep `Value` itself a plain
/// ABI value: a borrowed argument must never be dropped by the shim.
#[repr(transparent)]
pub struct Owned(pub Value);

impl Drop for Owned {
    fn drop(&mut self) {
        unsafe { flet_drop(&mut self.0) };
    }
}

impl From<Owned> for Value {
    fn from(value: Owned) -> Self {
        std::mem::ManuallyDrop::new(value).0
    }
}

/// Keep each field until all the others have been built. The C functions
/// accepting arrays consume every element, including on failure.
pub fn parts<const N: usize>(values: [Owned; N]) -> [Value; N] {
    values.map(Value::from)
}

fn consume(mut made: Vec<Owned>, give: impl FnOnce(*mut Value, i64)) {
    give(made.as_mut_ptr().cast(), made.len() as i64);
    // The C call took all values. Keep the allocation for Vec to free.
    unsafe { made.set_len(0) };
}

/// Whether a file of the program writes parts of lines, with `print!`: Rust holds them back until their line ends.
static PRINTS: AtomicBool = AtomicBool::new(false);

/// What Rust printed comes out before what the program prints next. A file that holds the lock of its output for ever has no `print!`.
fn show() {
    if PRINTS.load(Ordering::Relaxed) {
        let _ = std::io::stdout().flush();
    }
}

/// Runs one function of the shim: `body` reads the arguments, calls, and gives the result. `prints`: its file has `print!`.
pub fn run<T: Into<Value>>(module: *mut c_void, status: *mut c_void, result: *mut Value, name: &'static std::ffi::CStr, prints: bool, body: impl FnOnce(&Here) -> Taken<T>) {
    let mut state = Call { module, status, name: name.as_ptr(), lent: std::ptr::null_mut(), outer: std::ptr::null_mut(), uses: [std::ptr::null_mut(); 4], used: 0, stays: 0 };
    quiet();
    unsafe { flet_release_forgotten() };
    if prints {
        PRINTS.store(true, Ordering::Relaxed);
    }
    let here = Here(unsafe { flet_begin(&mut state, module, status, name.as_ptr()) });
    match catch_unwind(AssertUnwindSafe(|| body(&here))) {
        Ok(Ok(value)) => unsafe { *result = value.into() },
        Ok(Err(Failed)) => unsafe { flet_give_null(result) },
        Err(panic) => {
            if panic.is::<Stopped>() {
                if !unsafe { flet_failed(here.0) } {
                    here.fail("FLET3108", "The runtime that kept this callback has released it.");
                }
            } else {
                here.fail("Panic", &said(&*panic));
            }
            unsafe { flet_give_null(result) };
        }
    }
    show();
    unsafe { flet_end(&mut state) };
}

/// What a panic says.
fn said(panic: &(dyn Any + Send)) -> String {
    if let Some(message) = panic.downcast_ref::<&str>() {
        (*message).to_string()
    } else if let Some(message) = panic.downcast_ref::<String>() {
        message.clone()
    } else {
        "the Rust code panicked".to_string()
    }
}

/// Unwinds from a function of the program that failed, through the Rust code that called it, to the shim.
struct Stopped;

/// Panics are told by the Error they become: nothing is printed for those of the shim's calls.
fn quiet() {
    static ONCE: std::sync::Once = std::sync::Once::new();
    ONCE.call_once(|| {
        let before = std::panic::take_hook();
        std::panic::set_hook(Box::new(move |info| {
            if std::env::var_os("RUST_BACKTRACE").is_some() && !info.payload().is::<Stopped>() {
                before(info);
            }
        }));
    });
}

// ── Values read ──

pub trait Take: Sized {
    // A user implementation of Hash, Eq, Ord or Drop may call back into
    // the program and remove this item from its parent during conversion.
    const MAY_CALL: bool = true;
    fn take(here: &Here, value: &Value) -> Taken<Self>;

    /// What a function of the program that failed gives to a cleanup that Rust runs while it leaves a call: nothing may stop it.
    fn blank() -> Option<Self> {
        None
    }
}

/// What a function that gives nothing gives.
impl Take for () {
    const MAY_CALL: bool = false;
    fn take(_: &Here, _: &Value) -> Taken<Self> {
        Ok(())
    }

    fn blank() -> Option<Self> {
        Some(())
    }
}

macro_rules! blanks {
    () => {
        fn blank() -> Option<Self> { Some(Self::default()) }
    };
}

macro_rules! integers {
    ($($type:ty, $letter:literal;)*) => {$(
        impl Take for $type {
            const MAY_CALL: bool = false;
            fn take(here: &Here, value: &Value) -> Taken<Self> {
                let taken = unsafe { flet_to_int(here.0, value, $letter as c_char) };
                here.after(taken as $type)
            }
            blanks!();
        }
    )*};
}
integers! { i8, b'a'; i16, b's'; i32, b'i'; i64, b'l'; isize, b'l'; u8, b'h'; u16, b't'; u32, b'j'; u64, b'm'; usize, b'm'; }

impl Take for f64 {
    const MAY_CALL: bool = false;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let taken = unsafe { flet_to_real(here.0, value) };
        here.after(taken)
    }
    blanks!();
}

impl Take for f32 {
    const MAY_CALL: bool = false;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let taken = unsafe { flet_to_single(here.0, value) };
        here.after(taken)
    }
    blanks!();
}

impl Take for bool {
    const MAY_CALL: bool = false;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let taken = unsafe { flet_to_bool(here.0, value) };
        here.after(taken)
    }
    blanks!();
}

impl Take for String {
    const MAY_CALL: bool = false;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let mut length = 0;
        let bytes = unsafe { flet_to_bytes(here.0, value, &mut length) };
        here.after(())?;
        if bytes.is_null() {
            return Err(here.fail("FLET2005", "null was given where Rust takes a text."));
        }
        // The runtime writes well-formed UTF-8.
        Ok(String::from_utf8_lossy(unsafe { std::slice::from_raw_parts(bytes, length) }).into_owned())
    }
    blanks!();
}

impl Take for char {
    const MAY_CALL: bool = false;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let text = String::take(here, value)?;
        let mut letters = text.chars();
        match (letters.next(), letters.next()) {
            (Some(letter), None) => Ok(letter),
            _ => Err(here.fail("FLET2005", "a text of one character is taken here.")),
        }
    }
    blanks!();
}

impl<T: Take> Take for Option<T> {
    const MAY_CALL: bool = T::MAY_CALL;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        if unsafe { flet_is_null(value) } { Ok(None) } else { T::take(here, value).map(Some) }
    }

    fn blank() -> Option<Self> {
        Some(None)
    }
}

impl<T: Take> Take for Box<T> {
    const MAY_CALL: bool = T::MAY_CALL;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        T::take(here, value).map(Box::new)
    }

    fn blank() -> Option<Self> {
        T::blank().map(Box::new)
    }
}

fn read_item<T: Take>(here: &Here, value: &Value) -> Taken<T> {
    if T::MAY_CALL {
        let held = Owned(unsafe { flet_hold_value(value) });
        T::take(here, &held.0)
    } else {
        T::take(here, value)
    }
}

fn collection_state(value: &Value) -> (i64, i32) {
    let mut version = 0;
    let count = unsafe { flet_collection_state(value, &mut version) };
    (count, version)
}

fn unchanged(here: &Here, container: &Value, before: (i64, i32)) -> Taken<()> {
    if collection_state(container) != before {
        unsafe { flet_fail_changed(here.0, container) };
        return Err(Failed);
    }
    here.after(())
}

impl<T: Take> Take for Vec<T> {
    const MAY_CALL: bool = T::MAY_CALL;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let count = unsafe { flet_count(here.0, value) };
        here.after(())?;
        let before = T::MAY_CALL.then(|| collection_state(value));
        let mut items = Vec::with_capacity(count);
        for index in 0..count {
            let item = unsafe { flet_item(here.0, value, index as i64) };
            items.push(read_item(here, &item)?);
            if let Some(state) = before {
                unchanged(here, value, state)?;
            }
        }
        Ok(items)
    }

    fn blank() -> Option<Self> {
        Some(Vec::new())
    }
}

impl<T: Take> Take for VecDeque<T> {
    const MAY_CALL: bool = T::MAY_CALL;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        Vec::take(here, value).map(VecDeque::from)
    }

    fn blank() -> Option<Self> {
        Some(VecDeque::new())
    }
}

impl<T: Take, const N: usize> Take for [T; N] {
    const MAY_CALL: bool = T::MAY_CALL;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let items = Vec::<T>::take(here, value)?;
        let count = items.len();
        items.try_into().map_err(|_| here.fail("FLET2005", &format!("a list of {N} elements is taken here, and it has {count}.")))
    }

    fn blank() -> Option<Self> {
        (0..N).map(|_| T::blank()).collect::<Option<Vec<_>>>()?.try_into().ok()
    }
}

fn entries<K: Take, V: Take>(here: &Here, value: &Value, mut keep: impl FnMut(K, V)) -> Taken<()> {
    let (mut at, mut key, mut held) = (0, null(), null());
    let before = (K::MAY_CALL || V::MAY_CALL).then(|| collection_state(value));
    while unsafe { flet_next_entry(here.0, value, &mut at, &mut key, &mut held) } {
        // A callback while reading the key may invalidate both borrows.
        let item = (K::MAY_CALL || V::MAY_CALL).then(|| Owned(unsafe { flet_hold_value(&held) }));
        let key = read_item(here, &key)?;
        let taken = V::take(here, &held)?;
        drop(item);
        keep(key, taken);
        if let Some(state) = before {
            unchanged(here, value, state)?;
        }
    }
    here.after(())
}

impl<K: Take + Eq + Hash, V: Take> Take for HashMap<K, V> {
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let mut map = HashMap::new();
        entries(here, value, |key, held| { map.insert(key, held); })?;
        Ok(map)
    }
    blanks!();
}

impl<K: Take + Ord, V: Take> Take for BTreeMap<K, V> {
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        let mut map = BTreeMap::new();
        entries(here, value, |key, held| { map.insert(key, held); })?;
        Ok(map)
    }
    blanks!();
}

fn members<T: Take>(here: &Here, value: &Value) -> Taken<Vec<T>> {
    let list = Owned(unsafe { flet_set_items(here.0, value) });
    here.after(())?;
    Vec::take(here, &list.0)
}

impl<T: Take + Eq + Hash> Take for HashSet<T> {
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        members(here, value).map(|items| items.into_iter().collect())
    }
    blanks!();
}

impl<T: Take + Ord> Take for BTreeSet<T> {
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        members(here, value).map(|items| items.into_iter().collect())
    }
    blanks!();
}

/// A record of the program, when it is the one numbered `record`.
pub fn record(here: &Here, value: &Value, record: i32) -> Taken<()> {
    let is = unsafe { flet_is_record(here.0, value, record) };
    here.after(())?;
    if is { Ok(()) } else { Err(Failed) }
}

/// The variant of an enum of the program.
pub fn variant(here: &Here, value: &Value, enumeration: i32) -> Taken<i32> {
    let variant = unsafe { flet_is_variant(here.0, value, enumeration) };
    here.after(variant)
}

pub fn field<T: Take>(here: &Here, value: &Value, index: i32) -> Taken<T> {
    let field = unsafe { flet_field(value, index) };
    read_item(here, &field)
}

pub fn unknown(here: &Here) -> Failed {
    here.fail("FLET2005", "Unknown enum variant.")
}

// ── Values made ──

pub trait Give {
    fn give(self, here: &Here) -> Value;
}

macro_rules! numbers {
    ($($type:ty)*) => {$(
        impl Give for $type {
            fn give(self, _: &Here) -> Value {
                let mut value = null();
                unsafe { flet_give_int(&mut value, self as i64) };
                value
            }
        }
        impl Give for &$type {
            fn give(self, here: &Here) -> Value { (*self).give(here) }
        }
    )*};
}
numbers! { i8 i16 i32 i64 isize u8 u16 u32 }

macro_rules! larges {
    ($($type:ty)*) => {$(
        impl Give for $type {
            fn give(self, here: &Here) -> Value {
                let mut value = null();
                unsafe { flet_give_unsigned(here.0, &mut value, self as u64) };
                value
            }
        }
        impl Give for &$type {
            fn give(self, here: &Here) -> Value { (*self).give(here) }
        }
    )*};
}
larges! { u64 usize }

macro_rules! reals {
    ($($type:ty)*) => {$(
        impl Give for $type {
            fn give(self, _: &Here) -> Value {
                let mut value = null();
                unsafe { flet_give_real(&mut value, self as f64) };
                value
            }
        }
        impl Give for &$type {
            fn give(self, here: &Here) -> Value { (*self).give(here) }
        }
    )*};
}
reals! { f32 f64 }

impl Give for bool {
    fn give(self, _: &Here) -> Value {
        let mut value = null();
        unsafe { flet_give_bool(&mut value, self) };
        value
    }
}

impl Give for &bool {
    fn give(self, here: &Here) -> Value {
        (*self).give(here)
    }
}

impl Give for () {
    fn give(self, _: &Here) -> Value {
        null()
    }
}

impl Give for &str {
    fn give(self, here: &Here) -> Value {
        let mut value = null();
        unsafe { flet_give_bytes(here.0, &mut value, self.as_ptr(), self.len()) };
        value
    }
}

impl Give for String {
    fn give(self, here: &Here) -> Value {
        self.as_str().give(here)
    }
}

impl Give for &String {
    fn give(self, here: &Here) -> Value {
        self.as_str().give(here)
    }
}

impl Take for std::path::PathBuf {
    const MAY_CALL: bool = false;
    fn take(here: &Here, value: &Value) -> Taken<Self> {
        String::take(here, value).map(std::path::PathBuf::from)
    }
    blanks!();
}

impl Give for &std::path::Path {
    fn give(self, here: &Here) -> Value {
        // The names of files are bytes to some systems: another text would name another file.
        self.to_str().map_or_else(|| {
            here.fail("FLET2005", "a path that is not UTF-8 was given, which no String holds: give its bytes, as a Vec<u8>.");
            null()
        }, |text| text.give(here))
    }
}

impl Give for &std::path::PathBuf {
    fn give(self, here: &Here) -> Value {
        self.as_path().give(here)
    }
}

impl Give for std::path::PathBuf {
    fn give(self, here: &Here) -> Value {
        self.as_path().give(here)
    }
}

impl Give for std::borrow::Cow<'_, str> {
    fn give(self, here: &Here) -> Value {
        (&*self).give(here)
    }
}

impl Give for char {
    fn give(self, here: &Here) -> Value {
        self.to_string().give(here)
    }
}

impl Give for &char {
    fn give(self, here: &Here) -> Value {
        (*self).give(here)
    }
}

impl<T: Give> Give for Option<T> {
    fn give(self, here: &Here) -> Value {
        self.map_or_else(null, |value| value.give(here))
    }
}

impl<'a, T> Give for &'a Option<T> where &'a T: Give {
    fn give(self, here: &Here) -> Value {
        self.as_ref().map_or_else(null, |value| value.give(here))
    }
}

impl<T: Give> Give for Box<T> {
    fn give(self, here: &Here) -> Value {
        (*self).give(here)
    }
}

impl<'a, T> Give for &'a Box<T> where &'a T: Give {
    fn give(self, here: &Here) -> Value {
        (&**self).give(here)
    }
}

pub fn list<T: Give>(here: &Here, items: impl Iterator<Item = T>) -> Value {
    let made = items.map(|item| Owned(item.give(here))).collect();
    let mut value = null();
    consume(made, |items, count| unsafe { flet_give_list(here.0, &mut value, items, count) });
    value
}

fn set<T: Give>(here: &Here, items: impl Iterator<Item = T>) -> Value {
    let made = items.map(|item| Owned(item.give(here))).collect();
    let mut value = null();
    consume(made, |items, count| unsafe { flet_give_set(here.0, &mut value, items, count) });
    value
}

fn map<K: Give, V: Give>(here: &Here, entries: impl Iterator<Item = (K, V)>) -> Value {
    let mut made = Vec::new();
    for (key, held) in entries {
        made.push(Owned(key.give(here)));
        made.push(Owned(held.give(here)));
    }
    let mut value = null();
    consume(made, |pairs, len| unsafe { flet_give_map(here.0, &mut value, pairs, len / 2) });
    value
}

macro_rules! sequences {
    ($(($($parameter:tt)*) $type:ty;)*) => {$(
        impl<T: Give $($parameter)*> Give for $type {
            fn give(self, here: &Here) -> Value { list(here, self.into_iter()) }
        }
        impl<'a, T $($parameter)*> Give for &'a $type where &'a T: Give {
            fn give(self, here: &Here) -> Value { list(here, self.iter()) }
        }
    )*};
}
sequences! { () Vec<T>; () VecDeque<T>; (, const N: usize) [T; N]; }

impl<'a, T> Give for &'a [T] where &'a T: Give {
    fn give(self, here: &Here) -> Value {
        list(here, self.iter())
    }
}

macro_rules! sets {
    ($($type:ident)*) => {$(
        impl<T: Give> Give for $type<T> {
            fn give(self, here: &Here) -> Value { set(here, self.into_iter()) }
        }
        impl<'a, T> Give for &'a $type<T> where &'a T: Give {
            fn give(self, here: &Here) -> Value { set(here, self.iter()) }
        }
    )*};
}
sets! { HashSet BTreeSet }

macro_rules! maps {
    ($($type:ident)*) => {$(
        impl<K: Give, V: Give> Give for $type<K, V> {
            fn give(self, here: &Here) -> Value { map(here, self.into_iter()) }
        }
        impl<'a, K, V> Give for &'a $type<K, V> where &'a K: Give, &'a V: Give {
            fn give(self, here: &Here) -> Value { map(here, self.iter()) }
        }
    )*};
}
maps! { HashMap BTreeMap }

/// A value that is made already.
pub struct Given(pub Value);

impl Give for Given {
    fn give(self, _: &Here) -> Value {
        self.0
    }
}

pub fn give_record(here: &Here, record: i32, fields: &mut [Value]) -> Value {
    let mut value = null();
    unsafe { flet_give_record(here.0, &mut value, record, fields.as_mut_ptr(), fields.len() as i32) };
    value
}

pub fn give_variant(here: &Here, enumeration: i32, variant: i32, parts: &mut [Value]) -> Value {
    let mut value = null();
    unsafe { flet_give_variant(here.0, &mut value, enumeration, variant, parts.as_mut_ptr(), parts.len() as i32) };
    value
}

/// An Error of the program, as a value.
pub fn give_error(here: &Here, code: &str, message: &str) -> Value {
    let (code, message, mut value) = (text(code), text(message), null());
    unsafe { flet_give_error(here.0, &mut value, code.as_ptr(), message.as_ptr()) };
    value
}

/// Writes what Rust left in a list it was lent.
pub fn refill<T: Give>(here: &Here, value: &Value, items: Vec<T>) {
    let made = items.into_iter().map(|item| Owned(item.give(here))).collect();
    consume(made, |items, count| unsafe { flet_refill_list(here.0, value, items, count) });
}

/// A `ref` argument, read; and written back.
pub fn load<T: Take>(here: &Here, reference: &Value) -> Taken<T> {
    let held = Owned(unsafe { flet_load_ref(here.0, reference) });
    here.after(())?;
    T::take(here, &held.0)
}

pub fn store<T: Give>(here: &Here, reference: &Value, value: T) {
    let mut made = value.give(here);
    unsafe { flet_store_ref(here.0, reference, &mut made) };
}

// ── Objects ──
// The program holds a Rust value in a box of its own. Rust's rule on borrows is kept there when the program runs: a value
// changed by one call cannot be read by another that runs inside it.

pub type Slot<T> = RefCell<Option<T>>;

unsafe extern "C" fn let_go<T>(address: *mut c_void) {
    let _ = catch_unwind(AssertUnwindSafe(|| drop(unsafe { Box::from_raw(address as *mut Slot<T>) })));
    show();
}

pub fn hold<T>(here: &Here, class: i32, object: T) -> Value {
    let address = Box::into_raw(Box::new(RefCell::new(Some(object)))) as *mut c_void;
    let mut value = null();
    unsafe { flet_give_held(here.0, &mut value, class, address, Some(let_go::<T>)) };
    value
}

/// The same for a constructor, whose instance the program made.
pub fn hold_loose<T>(here: &Here, object: T) -> Value {
    let address = Box::into_raw(Box::new(RefCell::new(Some(object)))) as *mut c_void;
    let mut value = null();
    unsafe { flet_give_loose(here.0, &mut value, address, Some(let_go::<T>)) };
    value
}

fn slot<'a, T>(here: &'a Here, value: &Value, class: i32) -> Taken<&'a Slot<T>> {
    let address = unsafe { flet_to_held(here.0, value, class) };
    here.after(())?;
    if address.is_null() {
        return Err(here.fail("FLET2005", "null was given where Rust takes an object."));
    }
    Ok(unsafe { &*(address as *const Slot<T>) })
}

pub fn shared<'a, T>(here: &'a Here, value: &Value, class: i32) -> Taken<Ref<'a, T>> {
    let slot = slot::<T>(here, value, class)?;
    let held = slot.try_borrow().map_err(|_| here.fail("FLET3109", "this object is being changed by the call that runs now: it cannot be read inside it."))?;
    Ref::filter_map(held, |object| object.as_ref()).map_err(|_| gone(here))
}

pub fn changed<'a, T>(here: &'a Here, value: &Value, class: i32) -> Taken<RefMut<'a, T>> {
    let slot = slot::<T>(here, value, class)?;
    let held = slot.try_borrow_mut().map_err(|_| here.fail("FLET3109", "this object is used by the call that runs now: it cannot be changed inside it."))?;
    RefMut::filter_map(held, |object| object.as_mut()).map_err(|_| gone(here))
}

/// The object itself, which the function keeps: the program's instance holds nothing afterwards.
pub fn moved<T>(here: &Here, value: &Value, class: i32) -> Taken<T> {
    let slot = slot::<T>(here, value, class)?;
    let mut held = slot.try_borrow_mut().map_err(|_| here.fail("FLET3109", "this object is used by the call that runs now: it cannot be given away inside it."))?;
    held.take().ok_or_else(|| gone(here))
}

fn gone(here: &Here) -> Failed {
    here.fail("FLET3107", "this object was given to a Rust function that keeps it: nothing is left here.")
}

// ── Functions of the program ──

/// An opaque number, never a pointer into the program. The name is the
/// static C string passed by the generated shim to run().
#[derive(Clone, Copy)]
pub struct Number {
    kept: usize,
    name: &'static std::ffi::CStr,
}

/// A function of the program, kept until Rust drops what holds it.
struct Kept(Number);

impl Drop for Kept {
    fn drop(&mut self) {
        unsafe { flet_forget(self.0.kept as *mut c_void) };
    }
}

#[derive(Clone)]
pub struct Callback(Arc<Kept>);

impl Callback {
    pub fn call<R: Take, A: AsMut<[Value]>>(&self, given: impl FnOnce(&Here) -> A) -> R {
        self.0.0.call(given)
    }
}

fn number(here: &Here, kept: *mut c_void) -> Taken<Number> {
    here.after(())?;
    if kept.is_null() {
        return Err(here.fail("FLET2005", "null was given where Rust takes a function."));
    }
    Ok(Number { kept: kept as usize, name: unsafe { std::ffi::CStr::from_ptr((*here.0).name) } })
}

pub fn keep(here: &Here, value: &Value) -> Taken<Callback> {
    let kept = unsafe { flet_hold_callback(here.0, value) };
    Ok(Callback(Arc::new(Kept(number(here, kept)?))))
}

// FletRegistration in fletllvm-foreign.h. Only the C registry knows if a
// failed conversion has a fresh entry to undo or reused an existing one.
#[repr(C)]
struct Registration {
    number: *mut c_void,
    slot: *mut *mut c_void,
    previous_owner: usize,
    index: i32,
    fresh: bool,
}

pub struct Prepared(Number, Registration);

impl Drop for Prepared {
    fn drop(&mut self) {
        unsafe { flet_cancel_registration(&mut self.1) }
    }
}

impl Prepared {
    pub fn commit(self) -> Number {
        std::mem::ManuallyDrop::new(self).0
    }
}

/// A Copy + 'static closure has no last-drop notification. Keep its
/// callable in the runtime until shutdown, with no Rust heap allocation.
pub fn prepare(here: &Here, value: &Value) -> Taken<Prepared> {
    let mut reg = std::mem::MaybeUninit::uninit();
    let kept = unsafe { flet_copy_callback(here.0, value, reg.as_mut_ptr()) };
    Ok(Prepared(number(here, kept)?, unsafe { reg.assume_init() }))
}

// A conversion can unwind through the shim. In particular, never leave a
// library locked or a pointer to a Rust stack frame in the runtime.
struct Entered {
    call: *mut Call,
    back: Value,
    before: Value,
    had_failed: bool,
}

impl Drop for Entered {
    fn drop(&mut self) {
        unsafe {
            if self.had_failed {
                flet_throw(self.call, &mut self.before);
            }
            flet_leave(self.call, &mut self.back);
        }
    }
}

impl Number {
    /// Calls the program's function with what `given` makes, and reads what it returns. When it fails, the Rust code that
    /// called is left at once, and the program's failure goes on.
    ///
    /// Rust runs its cleanups, the `drop` of a guard for one, while it leaves a call that failed. A function of the program that one of
    /// them calls runs too, the first failure put aside; when it fails in its turn, it is answered with a blank, since Rust ends the
    /// process on a second panic, and its failure is the one that goes on, as that of a `finally` is.
    pub fn call<R: Take, A: AsMut<[Value]>>(&self, given: impl FnOnce(&Here) -> A) -> R {
        let mut state = Call { module: std::ptr::null_mut(), status: std::ptr::null_mut(), name: self.name.as_ptr(), lent: std::ptr::null_mut(), outer: std::ptr::null_mut(), uses: [std::ptr::null_mut(); 4], used: 0, stays: 0 };
        show();
        let kept = self.kept as *mut c_void;
        let here = Here(unsafe { flet_enter(kept, &mut state, self.name.as_ptr()) });
        let mut entered = Entered { call: here.0, back: null(), before: null(), had_failed: false };
        if state.module.is_null() {
            drop(entered);
            return R::blank().unwrap_or_else(|| self.stop());
        }
        entered.had_failed = unsafe { flet_take_error(here.0, &mut entered.before) };
        let mut values = given(&here);
        let values = values.as_mut();
        unsafe { flet_call_back(here.0, kept, values.as_mut_ptr(), values.len() as i32, &mut entered.back) };
        let answer = here.after(()).and_then(|()| R::take(&here, &entered.back));
        // Without a call outside, an object is being let go: the runtime says what failed, and there is nothing to leave.
        let is_alone = state.outer.is_null();
        drop(entered);
        match answer {
            Ok(answer) => answer,
            Err(Failed) if is_alone || std::thread::panicking() => R::blank().unwrap_or_else(|| self.stop()),
            Err(Failed) => resume_unwind(Box::new(Stopped)),
        }
    }

    fn stop<R>(&self) -> R {
        if !std::thread::panicking() {
            resume_unwind(Box::new(Stopped));
        }
        let name = self.name.to_string_lossy();
        eprintln!("FLET3108: '{name}' called a function of the program while it was left because of a failure, and that function failed too: Rust needs what it gives.");
        std::process::abort();
    }
}
