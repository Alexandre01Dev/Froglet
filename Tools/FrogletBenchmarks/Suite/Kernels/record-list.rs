// record-list, Rust: a `Vec` of structs per pass, grown by `push` from empty as Froglet's list is.

struct Item {
    #[allow(dead_code)]
    id: i64,
    price: i64,
    quantity: i64,
}

pub fn kernel(iterations: i64) -> i64 {
    let mut checksum: i64 = 0;
    let passes = iterations / 256;
    for pass in 0..passes {
        let mut items: Vec<Item> = Vec::new();
        for index in 0..256 {
            items.push(Item { id: index, price: (index * 37 + pass) % 101, quantity: index % 5 });
        }
        let mut total: i64 = 0;
        let mut best: i64 = 0;
        for item in &items {
            total += item.price * item.quantity;
            if item.price > best {
                best = item.price;
            }
        }
        checksum += total + best;
    }
    checksum
}
