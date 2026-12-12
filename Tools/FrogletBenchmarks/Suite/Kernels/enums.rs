// enums, Rust: the payload enum is a Rust `enum` with tuple variants and the plain one a fieldless `enum`, both
// matched exhaustively; a Rust enum is a value, so nothing is allocated where Froglet and C# allocate each shape.

enum Shape {
    Circle(i64),
    Rect(i64, i64),
    Empty,
}

#[derive(Clone, Copy)]
enum Direction {
    North,
    East,
    South,
    West,
}

fn area(shape: &Shape) -> i64 {
    match shape {
        Shape::Circle(radius) => 3 * radius * radius,
        Shape::Rect(width, height) => width * height,
        Shape::Empty => 0,
    }
}

fn turn(direction: Direction) -> Direction {
    match direction {
        Direction::North => Direction::East,
        Direction::East => Direction::South,
        Direction::South => Direction::West,
        Direction::West => Direction::North,
    }
}

fn ordinal(direction: Direction) -> i64 {
    match direction {
        Direction::North => 0,
        Direction::East => 1,
        Direction::South => 2,
        Direction::West => 3,
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    let mut heading = Direction::North;
    for index in 0..iterations {
        let shape = match index % 3 {
            0 => Shape::Circle(index % 13),
            1 => Shape::Rect(index % 7, index % 11),
            _ => Shape::Empty,
        };
        checksum += area(&shape) + ordinal(heading);
        heading = turn(heading);
    }
    checksum
}
