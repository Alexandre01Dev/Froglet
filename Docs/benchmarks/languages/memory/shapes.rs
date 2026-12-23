// The shapes of shapes.flet in Rust: Rc for what Froglet counts, Box where one owner is enough, the standard collections.
// process::exit at the end: what the drops do is not what is measured.
#![allow(dead_code)]
use std::collections::{BTreeMap, BinaryHeap, HashMap, HashSet, VecDeque};
use std::rc::Rc;

const COUNT: i64 = 1_000_000;
struct One { value: i64 }
struct Three { id: i64, x: f64, y: f64 }
struct Flags { a: bool, b: bool, c: bool, d: bool }
struct Link { value: i64, next: Option<Rc<Link>> }
struct Tree { left: Option<Rc<Tree>>, right: Option<Rc<Tree>> }
struct Point { x: f64, y: f64 }
struct Item { name: &'static str, price: f64, count: i64 }
enum Shape { Circle(f64), Rect(f64, f64) }

fn build(depth: i32) -> Rc<Tree> {
    if depth == 0 { Rc::new(Tree { left: None, right: None }) } else { Rc::new(Tree { left: Some(build(depth - 1)), right: Some(build(depth - 1)) }) }
}

fn main() {
    let what = std::env::args().nth(1).unwrap_or_default();
    match what.as_str() {
        "ints" => { let mut all: Vec<i64> = Vec::new(); for i in 0..COUNT { all.push(i); } println!("{} {}", all.len(), all[77]); std::process::exit(0) }
        "bools" => { let mut all: Vec<bool> = Vec::new(); for i in 0..COUNT { all.push(i % 3 == 0); } println!("{} {}", all.len(), all[77]); std::process::exit(0) }
        "optionals" => { let mut all: Vec<Option<i64>> = Vec::new(); for i in 0..COUNT { all.push(if i % 3 == 0 { None } else { Some(i) }); } println!("{} {:?}", all.len(), all[77]); std::process::exit(0) }
        "points" => { let mut all: Vec<Point> = Vec::new(); for i in 0..COUNT { all.push(Point { x: i as f64 * 0.5, y: i as f64 * 0.25 }); } println!("{} {} {}", all.len(), all[77].x, all[77].y); std::process::exit(0) }
        "ones" => { let mut all: Vec<Rc<One>> = Vec::new(); for i in 0..COUNT { all.push(Rc::new(One { value: i })); } println!("{} {}", all.len(), all[77].value); std::process::exit(0) }
        "objects" => { let mut all: Vec<Rc<Three>> = Vec::new(); for i in 0..COUNT { all.push(Rc::new(Three { id: i, x: i as f64 * 0.5, y: i as f64 * 0.25 })); } println!("{} {} {}", all.len(), all[77].x + all[77].y, all[77].id); std::process::exit(0) }
        "flags" => { let mut all: Vec<Rc<Flags>> = Vec::new(); for i in 0..COUNT { let a = i % 2 == 0; all.push(Rc::new(Flags { a, b: !a, c: a, d: !a })); } let f = &all[77]; println!("{} {}", all.len(), f.b ^ f.a ^ f.c ^ f.d); std::process::exit(0) }
        "chain" => { let mut head: Option<Rc<Link>> = None; for i in 0..COUNT { head = Some(Rc::new(Link { value: i, next: head })); } let first = head.as_ref().unwrap(); println!("{} {}", first.value, first.next.is_some()); std::process::exit(0) }
        "tree" => { let top = build(19); println!("{} {}", top.left.is_some(), top.right.is_some()); std::process::exit(0) }
        "records" => { let mut all: Vec<Rc<Item>> = Vec::new(); for i in 0..COUNT { all.push(Rc::new(Item { name: "lily", price: i as f64 * 0.5, count: i })); } println!("{} {} {} {}", all.len(), all[77].name, all[77].price, all[77].count); std::process::exit(0) }
        "enums" => { let mut all: Vec<Rc<Shape>> = Vec::new(); for i in 0..COUNT { all.push(Rc::new(if i % 2 == 0 { Shape::Circle(i as f64 * 0.5) } else { Shape::Rect(i as f64 * 0.5, 2.0) })); } let mut sum = 0.0; for shape in all.iter().take(9) { sum += match **shape { Shape::Circle(r) => r, Shape::Rect(w, h) => w * h }; } println!("{} {}", all.len(), sum); std::process::exit(0) }
        "texts" => { let mut all: Vec<String> = Vec::new(); for i in 0..COUNT { all.push(format!("item {}", i)); } println!("{} {}", all.len(), all[77]); std::process::exit(0) }
        "long-texts" => { let mut all: Vec<String> = Vec::new(); for i in 0..COUNT { all.push(format!("a text of about a hundred characters, as a line of a log or of a page has, with a number at its end {}", i)); } println!("{} {}", all.len(), all[77].len()); std::process::exit(0) }
        "lists" => { let mut all: Vec<Rc<Vec<i64>>> = Vec::new(); for i in 0..COUNT { all.push(Rc::new(vec![i, i + 1, i + 2])); } println!("{} {}", all.len(), all[77][1]); std::process::exit(0) }
        "empty-lists" => { let mut all: Vec<Rc<Vec<i64>>> = Vec::new(); for _ in 0..COUNT { all.push(Rc::new(Vec::new())); } println!("{} {}", all.len(), all[77].len()); std::process::exit(0) }
        "closures" => { let mut all: Vec<Rc<dyn Fn(i64) -> i64>> = Vec::new(); for i in 0..COUNT { all.push(Rc::new(move |n| n + i)); } println!("{} {}", all.len(), all[77](1)); std::process::exit(0) }
        "map-int" => { let mut all: HashMap<i64, i64> = HashMap::new(); for i in 0..COUNT { all.insert(i * 7, i); } println!("{} {}", all.len(), all[&77]); std::process::exit(0) }
        "map-text" => { let mut all: HashMap<String, i64> = HashMap::new(); for i in 0..COUNT { all.insert(format!("key {}", i), i); } println!("{} {}", all.len(), all["key 77"]); std::process::exit(0) }
        "set-int" => { let mut all: HashSet<i64> = HashSet::new(); for i in 0..COUNT { all.insert(i * 7); } println!("{} {}", all.len(), all.contains(&77)); std::process::exit(0) }
        "deque" => { let mut all: VecDeque<i64> = VecDeque::new(); for i in 0..COUNT { all.push_back(i); } println!("{} {}", all.len(), all[0]); std::process::exit(0) }
        "queue" => { let mut all: BinaryHeap<std::cmp::Reverse<(i64, i64)>> = BinaryHeap::new(); for i in 0..COUNT { all.push(std::cmp::Reverse((i % 1000, i))); } println!("{} {}", all.len(), all.peek().unwrap().0.1); std::process::exit(0) }
        "sorted-map" => { let mut all: BTreeMap<i64, i64> = BTreeMap::new(); for i in 0..COUNT { all.insert(i * 7919 % 1000003, i); } println!("{} {}", all.len(), all.keys().next().unwrap()); std::process::exit(0) }
        _ => println!("0"),
    }
}
