// step, Rust: the `Copy` struct passed to `step` and returned by value, updated with struct update syntax
// (`..state`) as Froglet's `with` updates the record. A Rust struct is a value: no allocation, where Froglet and C#
// allocate each copy.

#[derive(Clone, Copy)]
struct State {
    position: i64,
    velocity: i64,
    steps: i64,
}

fn step(state: State) -> State {
    let next = State { position: state.position + state.velocity, steps: state.steps + 1, ..state };
    if next.position > 1000 {
        return State { velocity: -1, ..next };
    }
    if next.position < 0 {
        return State { velocity: 1, ..next };
    }
    next
}

pub fn kernel(iterations: i64) -> i64 {
    let mut state = State { position: 0, velocity: 1, steps: 0 };
    for _ in 0..iterations {
        state = step(state);
    }
    state.position * 1_000_000 + state.steps
}
