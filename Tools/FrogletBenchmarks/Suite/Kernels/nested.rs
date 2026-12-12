// nested, Rust: two `Copy` structs nested in a third, passed to `advance` and returned by value, `with` written as
// struct update syntax (`..body`). Rust structs are values, so nothing is allocated; Froglet and C# allocate each
// record.

#[derive(Clone, Copy)]
struct Point {
    x: i64,
    y: i64,
}

#[derive(Clone, Copy)]
struct Body {
    position: Point,
    velocity: Point,
    mass: i64,
}

fn advance(body: Body) -> Body {
    let position = body.position;
    Body { position: Point { x: position.x + body.velocity.x, y: position.y + body.velocity.y }, ..body }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut body = Body { position: Point { x: 0, y: 0 }, velocity: Point { x: 3, y: -2 }, mass: 5 };
    let mut checksum: i64 = 0;
    for _ in 0..iterations {
        body = advance(body);
        if body.position.x > 1000 {
            body = Body { velocity: Point { x: -3, y: body.velocity.y }, ..body };
        }
        if body.position.x < 0 {
            body = Body { velocity: Point { x: 3, y: body.velocity.y }, ..body };
        }
        if body.position.y < -1000 {
            body = Body { velocity: Point { x: body.velocity.x, y: 2 }, ..body };
        }
        if body.position.y > 0 {
            body = Body { velocity: Point { x: body.velocity.x, y: -2 }, ..body };
        }
        checksum += body.position.x + body.mass;
    }
    checksum + body.position.y
}
