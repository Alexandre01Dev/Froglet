//! The C ABI a Froglet facade binds (`frogrs.flet`). Every exported function is `#[no_mangle] extern "C"`, takes
//! and returns plain C types, and catches any panic before it reaches the boundary: unwinding into a foreign
//! frame is undefined behaviour, so a panic becomes an error code instead.

use std::ffi::{c_char, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};

/// Silences the default panic message once: a caught panic is an error code, not something to print.
fn quiet_panics() {
    static QUIET: std::sync::Once = std::sync::Once::new();
    QUIET.call_once(|| std::panic::set_hook(Box::new(|_| {})));
}

/// A checked sum: false, and nothing written, when it overflows.
#[no_mangle]
pub extern "C" fn frs_checked_add(a: i64, b: i64, sum: *mut i64) -> bool {
    match a.checked_add(b) {
        Some(value) => {
            // SAFETY: Froglet passes a `ref Int`, a cell valid for the call.
            unsafe { *sum = value };
            true
        }
        None => false,
    }
}

/// The mean of a List<Float>, passed as its elements and their count; NaN for an empty list.
#[no_mangle]
pub extern "C" fn frs_mean(values: *const f64, count: usize) -> f64 {
    if count == 0 {
        return f64::NAN;
    }
    // SAFETY: Froglet passes a list's elements and their count, valid for the call.
    let values = unsafe { std::slice::from_raw_parts(values, count) };
    values.iter().sum::<f64>() / count as f64
}

/// A string given as a pointer and a length of UTF-8 bytes, returned shouted and reversed: a new string Rust
/// owns until `frs_string_free` takes it back. NULL when the bytes are not UTF-8.
#[no_mangle]
pub extern "C" fn frs_shout(text: *const u8, length: usize) -> *mut c_char {
    // SAFETY: the pointer and length describe bytes Froglet keeps alive for the call.
    let bytes = unsafe { std::slice::from_raw_parts(text, length) };
    let Ok(text) = std::str::from_utf8(bytes) else {
        return std::ptr::null_mut();
    };
    let shouted: String = text.chars().rev().collect::<String>().to_uppercase();
    match CString::new(shouted) {
        Ok(owned) => owned.into_raw(),
        Err(_) => std::ptr::null_mut(),
    }
}

/// Takes back a string `frs_shout` or `frs_counter_describe` gave out. NULL is ignored.
#[no_mangle]
pub extern "C" fn frs_string_free(text: *mut c_char) {
    if !text.is_null() {
        // SAFETY: only pointers CString::into_raw returned come back here, each once.
        drop(unsafe { CString::from_raw(text) });
    }
}

/// Divides, panicking on a zero divisor as Rust's `/` does — and the panic is caught: 0 with the quotient
/// written, or -1 when the division panicked.
#[no_mangle]
pub extern "C" fn frs_divide(a: i64, b: i64, quotient: *mut i64) -> i32 {
    quiet_panics();
    match catch_unwind(|| a / b) {
        Ok(value) => {
            // SAFETY: a `ref Int` cell, valid for the call.
            unsafe { *quotient = value };
            0
        }
        Err(_) => -1,
    }
}

/// An opaque handle: the caller holds the pointer and gives it back to every call, and to `frs_counter_free`.
pub struct Counter {
    value: i64,
    history: Vec<i64>,
}

#[no_mangle]
pub extern "C" fn frs_counter_new(start: i64) -> *mut Counter {
    Box::into_raw(Box::new(Counter { value: start, history: Vec::new() }))
}

/// Adds to the counter; a sum that would overflow panics inside Rust and is caught: -1, nothing changed.
#[no_mangle]
pub extern "C" fn frs_counter_add(counter: *mut Counter, by: i64) -> i32 {
    quiet_panics();
    // SAFETY: a pointer frs_counter_new returned and frs_counter_free has not taken back.
    let counter = unsafe { &mut *counter };
    match catch_unwind(AssertUnwindSafe(|| {
        let next = counter.value.checked_add(by).expect("the counter overflowed");
        counter.history.push(by);
        counter.value = next;
    })) {
        Ok(()) => 0,
        Err(_) => -1,
    }
}

#[no_mangle]
pub extern "C" fn frs_counter_value(counter: *const Counter) -> i64 {
    // SAFETY: as for frs_counter_add.
    unsafe { (*counter).value }
}

/// "value after N additions", a string the caller frees with frs_string_free.
#[no_mangle]
pub extern "C" fn frs_counter_describe(counter: *const Counter) -> *mut c_char {
    // SAFETY: as for frs_counter_add.
    let counter = unsafe { &*counter };
    let text = format!("{} after {} additions", counter.value, counter.history.len());
    CString::new(text).map(CString::into_raw).unwrap_or(std::ptr::null_mut())
}

#[no_mangle]
pub extern "C" fn frs_counter_free(counter: *mut Counter) {
    if !counter.is_null() {
        // SAFETY: only pointers frs_counter_new returned, each freed once.
        drop(unsafe { Box::from_raw(counter) });
    }
}
