// float, Rust: the same `f64` arithmetic in the same order (rustc never fuses a multiply-add on its own). The
// kernel returns `result.to_bits() as i64`, the bit pattern C# compares through `BitConverter.DoubleToInt64Bits`.

pub fn kernel(iterations: i64) -> i64 {
    let mut x: f64 = 1.0;
    let mut v: f64 = 0.0;
    let mut energy: f64 = 0.0;
    let dt: f64 = 0.0078125;
    for _ in 0..iterations {
        let force = 0.0 - x / (1.0 + x * x);
        v = v + force * dt;
        x = x + v * dt;
        energy = energy + (v * v + x * x) * 0.5;
    }
    let result = energy + x;
    result.to_bits() as i64
}
