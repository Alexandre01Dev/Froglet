enum Jump { Landed(i32), Missed }

fn say(jump: Jump) -> String {
    match jump {
        Jump::Landed(m) => format!("{m} m"),
        Jump::Missed => "splash".to_string(),
    }
}

fn main() {
    println!("{}", say(Jump::Landed(3)));
    println!("{}", say(Jump::Missed));
}
