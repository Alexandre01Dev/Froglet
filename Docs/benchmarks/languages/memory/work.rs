// The shapes of work.flet in Rust: `work <shape>` with one owner (Box), `work <shape>-counted` with Rc and RefCell.
use std::cell::RefCell;
use std::collections::{HashMap, VecDeque};
use std::rc::{Rc, Weak};

struct Tree { left: Option<Box<Tree>>, right: Option<Box<Tree>> }
struct TreeCounted { left: Option<Rc<TreeCounted>>, right: Option<Rc<TreeCounted>> }
struct Link { value: i64, next: Option<Box<Link>> }
struct LinkCounted { value: i64, next: Option<Rc<LinkCounted>> }
struct Row { id: i64, size: i64 }
struct Child { parent: *const Child, left: Option<Box<Child>>, right: Option<Box<Child>> }
#[allow(dead_code)]
struct ChildCounted { parent: Weak<ChildCounted>, left: RefCell<Option<Rc<ChildCounted>>>, right: RefCell<Option<Rc<ChildCounted>>> }
struct BothCounted { value: i64, before: RefCell<Weak<BothCounted>>, after: RefCell<Option<Rc<BothCounted>>> }

fn build(depth: i32) -> Box<Tree> {
    Box::new(if depth == 0 { Tree { left: None, right: None } } else { Tree { left: Some(build(depth - 1)), right: Some(build(depth - 1)) } })
}
fn build_counted(depth: i32) -> Rc<TreeCounted> {
    Rc::new(if depth == 0 { TreeCounted { left: None, right: None } } else { TreeCounted { left: Some(build_counted(depth - 1)), right: Some(build_counted(depth - 1)) } })
}
fn count(tree: &Option<Box<Tree>>) -> i64 { match tree { None => 0, Some(t) => 1 + count(&t.left) + count(&t.right) } }
fn count_counted(tree: &Option<Rc<TreeCounted>>) -> i64 { match tree { None => 0, Some(t) => 1 + count_counted(&t.left) + count_counted(&t.right) } }
fn links(length: i64) -> Option<Box<Link>> { let mut head = None; for i in 0..length { head = Some(Box::new(Link { value: i, next: head })); } head }
fn links_counted(length: i64) -> Option<Rc<LinkCounted>> { let mut head = None; for i in 0..length { head = Some(Rc::new(LinkCounted { value: i, next: head })); } head }
fn total(head: &Option<Box<Link>>) -> i64 { let mut sum = 0; let mut at = head; while let Some(link) = at { sum += link.value; at = &link.next; } sum }
fn total_counted(head: &Option<Rc<LinkCounted>>) -> i64 { let mut sum = 0; let mut at = head.clone(); while let Some(link) = at { sum += link.value; at = link.next.clone(); } sum }
// A long chain is dropped link by link: the drop of the first would call itself once a link.
fn drop_links(mut head: Option<Box<Link>>) { while let Some(mut link) = head { head = link.next.take(); } }
fn drop_links_counted(mut head: Option<Rc<LinkCounted>>) { while let Some(link) = head { head = Rc::try_unwrap(link).ok().and_then(|mut link| link.next.take()); } }
fn grow(parent: *const Child, depth: i32) -> Box<Child> {
    let mut made = Box::new(Child { parent, left: None, right: None });
    if depth > 0 { let at: *const Child = &*made; made.left = Some(grow(at, depth - 1)); made.right = Some(grow(at, depth - 1)); }
    made
}
fn grow_counted(parent: Weak<ChildCounted>, depth: i32) -> Rc<ChildCounted> {
    let made = Rc::new(ChildCounted { parent, left: RefCell::new(None), right: RefCell::new(None) });
    if depth > 0 {
        *made.left.borrow_mut() = Some(grow_counted(Rc::downgrade(&made), depth - 1));
        *made.right.borrow_mut() = Some(grow_counted(Rc::downgrade(&made), depth - 1));
    }
    made
}

fn rows<P>(make: fn(Row) -> P, view: fn(&P) -> &Row) -> i64 {
    let mut sum = 0;
    for k in 0..1000 {
        let mut rows = Vec::new();
        for i in 0..1000 { rows.push(make(Row { id: i, size: k })); }
        for row in &rows { let row = view(row); sum += row.id + row.size; }
    }
    sum
}
fn shared() -> i64 {
    let rows: Vec<Box<Row>> = (0..1000).map(|i| Box::new(Row { id: i, size: 1 })).collect();
    let mut sum = 0;
    for k in 0..1000 { let mut picked: Vec<&Row> = Vec::new(); for row in &rows { picked.push(row); } sum += picked[k].id; }
    sum
}
fn shared_counted() -> i64 {
    let rows: Vec<Rc<Row>> = (0..1000).map(|i| Rc::new(Row { id: i, size: 1 })).collect();
    let mut sum = 0;
    for k in 0..1000 { let mut picked: Vec<Rc<Row>> = Vec::new(); for row in &rows { picked.push(row.clone()); } sum += picked[k].id; }
    sum
}
fn map<P>(make: fn(Row) -> P, view: fn(&P) -> &Row) -> i64 {
    let mut sum = 0;
    for k in 0..100 {
        let mut rows = HashMap::new();
        for i in 0..10000i64 { rows.insert(i * 7, make(Row { id: i, size: k })); }
        for i in 0..10000i64 { sum += view(&rows[&(i * 7)]).size; }
    }
    sum
}
fn queue<P>(make: fn(Row) -> P, view: fn(&P) -> &Row) -> i64 {
    let mut waiting = VecDeque::new();
    let mut sum = 0;
    for k in 0..1000000 {
        waiting.push_back(make(Row { id: k, size: 1 }));
        if waiting.len() > 1000 { sum += view(&waiting.pop_front().unwrap()).size; }
    }
    sum
}
fn ring_counted() -> i64 {
    let mut sum = 0;
    for k in 0..10000 {
        let first = Rc::new(BothCounted { value: k, before: RefCell::new(Weak::new()), after: RefCell::new(None) });
        let mut last = first.clone();
        for i in 1..100 {
            let next = Rc::new(BothCounted { value: i, before: RefCell::new(Rc::downgrade(&last)), after: RefCell::new(None) });
            *last.after.borrow_mut() = Some(next.clone());
            last = next;
        }
        *first.before.borrow_mut() = Rc::downgrade(&last);
        sum += first.before.borrow().upgrade().unwrap().value;
    }
    sum
}
fn texts() -> i64 {
    let mut sum = 0;
    for k in 0..1000 {
        let mut all = Vec::new();
        for i in 0..1000 { all.push(format!("item {}", i + k)); }
        for text in &all { sum += text.len() as i64; }
    }
    sum
}

fn main() {
    let shape = std::env::args().nth(1).unwrap_or_default();
    let sum: i64 = match shape.as_str() {
        "tree" => (0..32).map(|_| count(&Some(build(14)))).sum(),
        "tree-counted" => (0..32).map(|_| count_counted(&Some(build_counted(14)))).sum(),
        "chain" => (0..100).map(|_| { let head = links(10000); let sum = total(&head) % 1000; drop_links(head); sum }).sum(),
        "chain-counted" => (0..100).map(|_| { let head = links_counted(10000); let sum = total_counted(&head) % 1000; drop_links_counted(head); sum }).sum(),
        "walk" => { let head = links(1000); (0..1000).map(|_| total(std::hint::black_box(&head)) % 1000).sum() }
        "walk-counted" => { let head = links_counted(1000); (0..1000).map(|_| total_counted(std::hint::black_box(&head)) % 1000).sum() }
        "objects" => rows(Box::new, |row| row),
        "objects-counted" => rows(Rc::new, |row| row),
        "shared" => shared(),
        "shared-counted" => shared_counted(),
        "map" => map(Box::new, |row| row),
        "map-counted" => map(Rc::new, |row| row),
        "parent" => (0..32).map(|_| { let top = grow(std::ptr::null(), 14); (top.left.is_some() && top.parent.is_null()) as i64 }).sum(),
        "parent-counted" => (0..32).map(|_| grow_counted(Weak::new(), 14).left.borrow().is_some() as i64).sum(),
        "ring-counted" => ring_counted(),
        "texts" => texts(),
        "queue" => queue(Box::new, |row| row),
        "queue-counted" => queue(Rc::new, |row| row),
        _ => 0,
    };
    println!("{sum}");
}
