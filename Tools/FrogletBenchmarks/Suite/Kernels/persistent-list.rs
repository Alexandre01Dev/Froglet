// persistent-list, Rust: the standard library has no persistent vector (the `im` crate has one, which the suite
// cannot fetch offline), so this is a small one written for this size, as the hand-written C is: a three-level
// 32-way trie of `i64` whose nodes are shared through `Rc`, `set` copying the path to its element.

use std::rc::Rc;

enum Node {
    Branch([Option<Rc<Node>>; 32]),
    Leaf([i64; 32]),
}

fn assoc(node: Option<&Rc<Node>>, level: u32, index: usize, value: i64) -> Rc<Node> {
    if level == 0 {
        let mut values = match node.map(|node| &**node) {
            Some(Node::Leaf(values)) => *values,
            _ => [0; 32],
        };
        values[index & 31] = value;
        return Rc::new(Node::Leaf(values));
    }
    let mut children: [Option<Rc<Node>>; 32] = match node.map(|node| &**node) {
        Some(Node::Branch(children)) => children.clone(),
        _ => Default::default(),
    };
    let child = (index >> (level * 5)) & 31;
    children[child] = Some(assoc(children[child].as_ref(), level - 1, index, value));
    Rc::new(Node::Branch(children))
}

#[derive(Clone, Default)]
struct PersistentList {
    root: Option<Rc<Node>>,
    count: usize,
}

impl PersistentList {
    fn set(&self, index: usize, value: i64) -> PersistentList {
        assert!(index <= self.count && index < 32 * 32 * 32, "index out of range");
        PersistentList { root: Some(assoc(self.root.as_ref(), 2, index, value)), count: self.count.max(index + 1) }
    }

    fn add(&self, value: i64) -> PersistentList {
        self.set(self.count, value)
    }

    fn get(&self, index: usize) -> i64 {
        assert!(index < self.count, "index out of range");
        let mut node = self.root.as_deref().expect("a non-empty list has a root");
        for level in [2u32, 1] {
            node = match node {
                Node::Branch(children) => children[(index >> (level * 5)) & 31].as_deref().expect("a full path"),
                Node::Leaf(_) => unreachable!(),
            };
        }
        match node {
            Node::Leaf(values) => values[index & 31],
            Node::Branch(_) => unreachable!(),
        }
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut current = PersistentList::default();
    for index in 0..4096 {
        current = current.add(index);
    }
    let mut saved = current.clone();
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let position = ((index * 7919) % 4096) as usize;
        current = current.set(position, index);
        checksum += current.get(((index * 31) % 4096) as usize) + saved.get(position);
        if index % 64 == 0 {
            saved = current.clone();
        }
    }
    checksum + current.count as i64
}
