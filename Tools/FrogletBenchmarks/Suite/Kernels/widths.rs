// widths, Rust: `u8`, `u16`, `u32` and `i32`. Each mixed expression is computed in a wider type through `From`
// and narrowed back with `try_from(..).expect(..)`, the range check Froglet makes on assignment; that check is a
// conversion, so it stays on in both builds, and only the `+`, `-` and `*` follow the overflow-checks setting.

pub fn kernel(iterations: i64) -> i64 {
    let mut accumulator: i32 = 0;
    let mut small: u8 = 0;
    let mut medium: u16 = 0;
    let mut large: u32 = 0;
    let mut checksum: i64 = 0;
    for _ in 0..iterations {
        small = u8::try_from((u32::from(small) + 7) % 251).expect("out of range for UInt8");
        medium = u16::try_from((u32::from(medium) + u32::from(small) * 3) % 65000).expect("out of range for UInt16");
        large = u32::try_from((u64::from(large) + u64::from(medium)) % 4_000_000_000).expect("out of range for UInt32");
        accumulator =
            i32::try_from(i64::from(accumulator) + i64::from(medium) - 32000).expect("out of range for Int32");
        if accumulator > 1_000_000 || accumulator < -1_000_000 {
            checksum += i64::from(accumulator);
            accumulator = 0;
        }
    }
    checksum + i64::from(accumulator) + i64::from(small) + i64::from(medium) + i64::from(large)
}
