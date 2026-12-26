#[derive(Clone, Copy)]
struct Node {
    value: i64,
    next: usize,
}

fn seed_value(x: i64) -> i64 {
    let a = Node { value: x, next: 1 };
    let b = Node { value: 0, next: 0 };
    let pair = [a, b];
    pair[pair[1].next].value
}

fn main() {
    let (mut sum, mut s) = (0_i64, 17_i64);
    for _ in 0..16384 {
        s = (s * 48271) % 2147483647;
        let step = 2 * (s as usize % 32) + 1;
        let mut nodes = [Node { value: 0, next: 0 }; 64];
        for (i, n) in nodes.iter_mut().enumerate() {
            n.value = seed_value(s + i as i64);
        }
        for (i, n) in nodes.iter_mut().enumerate() {
            n.next = (i + step) % 64;
        }
        for _ in 0..16 {
            s = (s * 48271) % 2147483647;
            nodes[s as usize % 64].next = (s as usize / 64) % 64;
        }
        let x = (s as usize / 4096) % 64;
        let y = (s as usize / 262144) % 64;
        sum += nodes[nodes[x].next].value;
        nodes[x].next = x;
        sum += nodes[nodes[nodes[y].next].next].value;
    }
    println!("{sum}");
}
