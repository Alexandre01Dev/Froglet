// exceptions, Rust: Rust has no exceptions, and the throw is caught by the direct caller, so this is a `Result`
// whose error carries the code and the message, tested by `match` where Froglet catches; a panic caught with
// `catch_unwind` would be Rust's unwinding, kept for bugs, not for an error the program expects one time in fifty.

struct Error {
    code: &'static str,
    #[allow(dead_code)]
    message: &'static str,
}

fn check(value: i64) -> Result<i64, Error> {
    if value % 50 == 0 {
        return Err(Error { code: "BAD_VALUE", message: "value is a multiple of fifty" });
    }
    Ok(value * 2)
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        match check(index % 1000) {
            Ok(value) => checksum += value,
            Err(error) => {
                if error.code == "BAD_VALUE" {
                    checksum += 9;
                }
            }
        }
    }
    checksum
}
