//! Calls the Froglet library scoring.flet from Rust, through its C ABI (Docs/froglet/c-abi.md).
//!
//! The `extern "C"` block mirrors scoring.h; the safe `Scoring` type around it owns the runtime, turns every
//! status into a `Result`, and frees the strings the library returns.

use std::ffi::{c_char, CStr};
use std::fmt;

#[repr(C)]
struct Runtime {
    _private: [u8; 0],
}

#[repr(C)]
struct Scorecard {
    _private: [u8; 0],
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
struct Jump {
    distance: i64,
    height: i64,
    clean: bool,
}

#[repr(C)]
struct FrogString {
    utf8: *mut c_char,
    length: usize,
}

const OK: i32 = 0;
const MEDALS: [&str; 4] = ["gold", "silver", "bronze", "none"];

extern "C" {
    fn scoring_abi_version() -> i32;
    fn scoring_runtime_create(runtime: *mut *mut Runtime) -> i32;
    fn scoring_runtime_destroy(runtime: *mut Runtime);
    fn scoring_error_code(runtime: *const Runtime) -> *const c_char;
    fn scoring_error_message(runtime: *const Runtime) -> *const c_char;
    fn scoring_string_free(string: *mut FrogString);
    fn scoring_score(runtime: *mut Runtime, jump: Jump, result: *mut i64) -> i32;
    fn scoring_medal(runtime: *mut Runtime, points: i64, result: *mut i32) -> i32;
    fn scoring_best(runtime: *mut Runtime, first: Jump, second: Jump, result: *mut Jump) -> i32;
    fn scoring_banner(runtime: *mut Runtime, name: *const c_char, name_length: usize, points: i64,
        result: *mut FrogString) -> i32;
    fn scoring_speed(runtime: *mut Runtime, metres: f64, seconds: f64, result: *mut f64) -> i32;
    fn scoring_average(runtime: *mut Runtime, total: i64, jumps: i64, result: *mut i64) -> i32;
    // The class Scorecard: an opaque handle with its constructor, a method, the fields' getters and its release.
    fn scoring_Scorecard_new(runtime: *mut Runtime, name: *const c_char, name_length: usize, result: *mut *mut Scorecard) -> i32;
    fn scoring_Scorecard_add(runtime: *mut Runtime, card: *mut Scorecard, jump: Jump, result: *mut i64) -> i32;
    fn scoring_Scorecard_get_jumps(runtime: *mut Runtime, card: *mut Scorecard, result: *mut i64) -> i32;
    fn scoring_Scorecard_get_best(runtime: *mut Runtime, card: *mut Scorecard, result: *mut i64) -> i32;
    fn scoring_Scorecard_get_name(runtime: *mut Runtime, card: *mut Scorecard, result: *mut FrogString) -> i32;
    fn scoring_Scorecard_release(card: *mut Scorecard);
}

/// A Froglet failure: the status, the error code and its message.
#[derive(Debug)]
struct FrogletError {
    status: i32,
    code: String,
    message: String,
}

impl fmt::Display for FrogletError {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(formatter, "(status {}): {} {}", self.status, self.code, self.message)
    }
}

/// The library's runtime; dropping it destroys the runtime.
struct Scoring {
    runtime: *mut Runtime,
}

impl Scoring {
    fn new() -> Result<Scoring, FrogletError> {
        assert_eq!(unsafe { scoring_abi_version() }, 2, "built for ABI version 2");
        let mut runtime = std::ptr::null_mut();
        let status = unsafe { scoring_runtime_create(&mut runtime) };
        let scoring = Scoring { runtime };
        scoring.check(status)?;
        Ok(scoring)
    }

    fn check(&self, status: i32) -> Result<(), FrogletError> {
        if status == OK {
            return Ok(());
        }
        let text = |pointer: *const c_char| unsafe { CStr::from_ptr(pointer) }.to_string_lossy().into_owned();
        Err(FrogletError {
            status,
            code: text(unsafe { scoring_error_code(self.runtime) }),
            message: text(unsafe { scoring_error_message(self.runtime) }),
        })
    }

    fn score(&self, jump: Jump) -> Result<i64, FrogletError> {
        let mut points = 0;
        self.check(unsafe { scoring_score(self.runtime, jump, &mut points) })?;
        Ok(points)
    }

    fn medal(&self, points: i64) -> Result<&'static str, FrogletError> {
        let mut medal = 0;
        self.check(unsafe { scoring_medal(self.runtime, points, &mut medal) })?;
        Ok(MEDALS[medal as usize])
    }

    fn best(&self, first: Jump, second: Jump) -> Result<Jump, FrogletError> {
        let mut best = Jump { distance: 0, height: 0, clean: false };
        self.check(unsafe { scoring_best(self.runtime, first, second, &mut best) })?;
        Ok(best)
    }

    fn banner(&self, name: &str, points: i64) -> Result<String, FrogletError> {
        let mut line = FrogString { utf8: std::ptr::null_mut(), length: 0 };
        self.check(unsafe { scoring_banner(self.runtime, name.as_ptr().cast(), name.len(), points, &mut line) })?;
        let bytes = unsafe { std::slice::from_raw_parts(line.utf8.cast::<u8>(), line.length) };
        let text = String::from_utf8(bytes.to_vec()).expect("the library returns UTF-8");
        unsafe { scoring_string_free(&mut line) };
        Ok(text)
    }

    fn speed(&self, metres: f64, seconds: f64) -> Result<f64, FrogletError> {
        let mut speed = 0.0;
        self.check(unsafe { scoring_speed(self.runtime, metres, seconds, &mut speed) })?;
        Ok(speed)
    }

    /// A Scorecard given the jumps: its name, jump count and best score. The handle is released before returning.
    fn scorecard(&self, name: &str, jumps: &[Jump]) -> Result<(String, i64, i64), FrogletError> {
        let mut card: *mut Scorecard = std::ptr::null_mut();
        self.check(unsafe { scoring_Scorecard_new(self.runtime, name.as_ptr().cast(), name.len(), &mut card) })?;
        let outcome = (|| {
            let mut points = 0;
            for jump in jumps {
                self.check(unsafe { scoring_Scorecard_add(self.runtime, card, *jump, &mut points) })?;
            }
            let (mut count, mut best) = (0, 0);
            self.check(unsafe { scoring_Scorecard_get_jumps(self.runtime, card, &mut count) })?;
            self.check(unsafe { scoring_Scorecard_get_best(self.runtime, card, &mut best) })?;
            let mut line = FrogString { utf8: std::ptr::null_mut(), length: 0 };
            self.check(unsafe { scoring_Scorecard_get_name(self.runtime, card, &mut line) })?;
            let bytes = unsafe { std::slice::from_raw_parts(line.utf8.cast::<u8>(), line.length) };
            let text = String::from_utf8(bytes.to_vec()).expect("the library returns UTF-8");
            unsafe { scoring_string_free(&mut line) };
            Ok((text, count, best))
        })();
        unsafe { scoring_Scorecard_release(card) };
        outcome
    }

    fn average(&self, total: i64, jumps: i64) -> Result<i64, FrogletError> {
        let mut average = 0;
        self.check(unsafe { scoring_average(self.runtime, total, jumps, &mut average) })?;
        Ok(average)
    }
}

impl Drop for Scoring {
    fn drop(&mut self) {
        unsafe { scoring_runtime_destroy(self.runtime) };
    }
}

fn main() -> Result<(), FrogletError> {
    let scoring = Scoring::new()?;
    let first = Jump { distance: 120, height: 30, clean: true };
    let second = Jump { distance: 150, height: 10, clean: false };
    let points = scoring.score(first)?;
    println!("first jump: {points} points");
    let best = scoring.best(first, second)?;
    println!("best jump: {} cm, {} cm high", best.distance, best.height);
    println!("medal: {}", scoring.medal(points)?);
    println!("{}", scoring.banner("  froggy  ", points)?);
    println!("speed: {} m/s", scoring.speed(1.5, 0.5)?);
    let (name, jumps, best) = scoring.scorecard("  froggy  ", &[first, second])?;
    println!("card of {name}: {jumps} jumps, best {best} points");
    if let Err(error) = scoring.score(Jump { distance: -5, height: 0, clean: false }) {
        println!("score of a foul failed {error}");
    }
    if let Err(error) = scoring.average(points, 0) {
        println!("average of no jumps failed {error}");
    }
    Ok(())
}
