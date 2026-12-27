struct Vertex {
    value: i64,
    next: usize,
}

fn pair(x: i64, y: i64) -> ([Vertex; 2], usize) {
    let left = Vertex { value: x, next: 1 };
    let right = Vertex { value: y, next: 0 };
    ([left, right], 1)
}

fn main() {
    let (mut s, mut sum) = (17_i64, 0_i64);
    for i in 0..1_000_000 {
        s = (s * 48271) % 2147483647;
        let (nodes, right) = pair(s, i);
        sum += nodes[nodes[right].next].value;
    }
    println!("{sum}");
}
