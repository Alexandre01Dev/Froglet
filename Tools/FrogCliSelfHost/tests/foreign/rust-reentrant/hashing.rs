//! A user-defined key can call Froglet while Rust is building a collection.
use std::cell::RefCell;
use std::cmp::Ordering;
use std::collections::{BTreeMap, HashMap, HashSet};
use std::hash::{Hash, Hasher};

thread_local! { static ARMED: RefCell<Option<Box<dyn Fn()>>> = const { RefCell::new(None) }; }
pub fn arm(f: Box<dyn Fn()>) { ARMED.with(|a| *a.borrow_mut() = Some(f)); }
pub fn unused() -> bool { ARMED.with(|a| a.borrow_mut().take()).is_some() }
fn fire() {
    let f = ARMED.with(|a| a.borrow_mut().take());
    if let Some(f) = f { f(); }
}

pub struct Key { pub id: i64 }
impl PartialEq for Key { fn eq(&self, other: &Self) -> bool { self.id == other.id } }
impl Eq for Key {}
impl Hash for Key { fn hash<H: Hasher>(&self, state: &mut H) { fire(); self.id.hash(state); } }
impl PartialOrd for Key { fn partial_cmp(&self, other: &Self) -> Option<Ordering> { Some(self.cmp(other)) } }
impl Ord for Key { fn cmp(&self, other: &Self) -> Ordering { fire(); self.id.cmp(&other.id) } }

pub struct Row { pub keys: HashSet<Key>, pub name: String }
pub struct Table { pub rows: Vec<Row>, pub title: String }
pub fn list(rows: Vec<Row>) -> String {
    rows.iter().map(|r| format!("{}:{}", r.keys.len(), r.name)).collect::<Vec<_>>().join(",")
}
pub fn one(row: Row) -> String { row.name }
pub fn table(t: Table) -> String { format!("{}/{}", list(t.rows), t.title) }
pub fn values(map: HashMap<String, Row>) -> String { list(map.into_values().collect()) }
pub fn hashed(map: HashMap<Key, String>) -> String { joined(map.into_iter().map(|(k, v)| (k.id, v)).collect()) }
pub fn ordered(map: BTreeMap<Key, String>) -> String { joined(map.into_iter().map(|(k, v)| (k.id, v)).collect()) }
pub fn back(f: impl Fn() -> Vec<Row>) -> String { list(f()) }
fn joined(mut pairs: Vec<(i64, String)>) -> String {
    pairs.sort();
    format!("{pairs:?}")
}
