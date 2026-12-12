// particles, Rust: a `Vec` of `Copy` structs, each replaced through its index by a struct-update copy
// (`..particle`) as Froglet's `with` replaces the record; the structs sit in the vector itself, so nothing is
// allocated per update, where Froglet and C# allocate a record.

#[derive(Clone, Copy)]
struct Particle {
    x: i64,
    velocity: i64,
}

pub fn kernel(iterations: i64) -> i64 {
    let mut particles: Vec<Particle> = Vec::new();
    for index in 0..1000 {
        particles.push(Particle { x: index, velocity: index % 7 - 3 });
    }
    let steps = iterations / 1000;
    for _ in 0..steps {
        for i in 0..particles.len() {
            let particle = particles[i];
            particles[i] = Particle { x: particle.x + particle.velocity, ..particle };
        }
    }
    let mut checksum: i64 = 0;
    for particle in &particles {
        checksum += particle.x;
    }
    checksum
}
