//! What frog reads of a Rust file is what rustc makes of it.

// The sign binds tighter than `as`; `<<` drops what leaves on the left.
pub const NONE: u32 = -1i32 as u32;
pub const MASK: u16 = -8i16 as u16;
pub const LOW: i8 = 200u8 as i8;
pub const SIGN: i32 = 1 << 31;
pub const BACK: i32 = (1 << 31) >> 31;
pub const WIDE: i64 = (1 << 31) as i64;
pub const PAGE: usize = 4 * 1024;
pub const PAGES: u32 = (PAGE as u32) << 20;
pub const STEP: f32 = 0.1;

pub fn none() -> u32 { NONE }
pub fn mask() -> u16 { MASK }
pub fn low() -> i8 { LOW }
pub fn sign() -> i32 { SIGN }
pub fn back() -> i32 { BACK }
pub fn wide() -> i64 { WIDE }
pub fn pages() -> u32 { PAGES }
pub fn step() -> f32 { STEP }

// What only rustc can tell.
#[cfg(target_feature = "avx512f")]
pub const LANES: i32 = 16;
#[cfg(not(target_feature = "avx512f"))]
pub const LANES: i32 = 4;
#[cfg(target_has_atomic = "64")]
pub const ATOMIC_BITS: i32 = 64;
#[cfg(not(target_has_atomic = "64"))]
pub const ATOMIC_BITS: i32 = 32;
#[cfg(target_feature = "avx512f")]
pub fn add_wide(a: i32) -> i32 { a + 16 }
#[cfg(not(target_feature = "avx512f"))]
pub fn add_wide(a: i32) -> i32 { a + 4 }
#[cfg(target_feature = "avx512f")]
pub fn only_wide() -> i32 { 16 }

/// A field and a variant that are not there.
pub struct Config {
    pub name: String,
    #[cfg(target_os = "nowhere")]
    pub handle: i64,
    pub size: i32,
}
pub enum Event {
    Key(i32),
    #[cfg(target_os = "nowhere")]
    Lost(i32),
    Quit,
}
pub fn config() -> Config { Config { name: "x".into(), size: 3 } }
pub fn next(n: i32) -> Event { if n == 0 { Event::Quit } else { Event::Key(n) } }

/// One that may be there: the struct is an object, whose sure fields are read.
pub struct Probe {
    pub size: i32,
    #[cfg(target_feature = "avx512f")]
    pub wide: i64,
}
pub fn probe() -> Probe { Probe { size: 5, #[cfg(target_feature = "avx512f")] wide: 0 } }

// Names that are the file's own.
type Id = u16;
type Row = [f64; WIDTH];
type Rows = Vec<Row>;
const WIDTH: usize = 3;
pub fn after(id: Id) -> Id { id + 1 }
pub fn all_after(ids: &[Id]) -> Vec<Id> { ids.iter().map(|id| id + 1).collect() }
pub fn total(row: Row) -> f64 { row.iter().sum() }
pub fn total_of(rows: &Rows) -> f64 { rows.iter().flatten().sum() }

/// One null cannot say two things.
pub fn cell(name: &str) -> Option<Option<i32>> { if name == "a" { Some(None) } else { None } }
pub fn describe(cell: Option<Option<i32>>) -> &'static str { if cell.is_none() { "none" } else { "some" } }
pub fn plain(f: fn(i32) -> i32) -> i32 { f(1) }
