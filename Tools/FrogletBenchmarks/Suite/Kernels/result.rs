// result, Rust: `Result<i64, &'static str>` built with `Ok`/`Err`, propagated by two `?` and matched. The error is
// the literal itself, as Froglet's and C#'s literal is not copied; a Rust `Result` is a value, where Froglet and
// C# allocate each `Ok` and `Err`.

fn parse(value: i64) -> Result<i64, &'static str> {
    if value % 10 == 0 {
        return Err("multiple of ten");
    }
    Ok(value * 2)
}

fn combine(a: i64, b: i64) -> Result<i64, &'static str> {
    let left = parse(a)?;
    let right = parse(b)?;
    Ok(left + right)
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        match combine(index % 97, index % 89) {
            Ok(value) => checksum += value,
            Err(message) => checksum += message.len() as i64,
        }
    }
    checksum
}
