// units, Rust: `f64` seconds and radians, what Froglet erases a Duration and an Angle to, the literals normalised
// as the lexer does (`16ms` is 16 / 1000, `3deg` is 3 * (PI / 180)) so the constants carry the same bits.

use std::f64::consts::PI;

pub fn kernel(iterations: i64) -> i64 {
    let mut elapsed: f64 = 0.0 / 1000.0;
    let step: f64 = 16.0 / 1000.0;
    let mut heading: f64 = 0.0 * (PI / 180.0);
    let second: f64 = 1.0;
    let three_degrees: f64 = 3.0 * (PI / 180.0);
    let full_turn: f64 = 360.0 * (PI / 180.0);
    let mut ticks: i64 = 0;
    let mut turns: i64 = 0;
    for _ in 0..iterations {
        elapsed = elapsed + step;
        heading = heading + three_degrees;
        if elapsed >= second {
            ticks += 1;
            elapsed = elapsed - second;
        }
        if heading >= full_turn {
            turns += 1;
            heading = heading - full_turn;
        }
    }
    ticks * 1000 + turns
}
