// state, Rust: a `Copy` struct replaced by struct update syntax (`..state`) around the loop, as Froglet's `with`
// replaces the record. A Rust struct is a value, so it lives on the stack; Froglet and C# allocate each copy.

#[derive(Clone, Copy)]
struct State {
    position: i64,
    velocity: i64,
    steps: i64,
}

pub fn kernel(iterations: i64) -> i64 {
    let mut state = State { position: 0, velocity: 1, steps: 0 };
    for _ in 0..iterations {
        state = State { position: state.position + state.velocity, steps: state.steps + 1, ..state };
        if state.position > 1000 {
            state = State { velocity: -1, ..state };
        }
        if state.position < 0 {
            state = State { velocity: 1, ..state };
        }
    }
    state.position * 1_000_000 + state.steps
}
