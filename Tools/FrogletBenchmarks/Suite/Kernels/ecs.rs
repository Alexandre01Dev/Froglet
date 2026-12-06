// ecs, Rust: the same entity-component-system written in Rust. A slot map of generations; per component a sparse
// set (packed members plus a slot-to-position table) and a `Vec` of structs indexed by slot; a query that
// snapshots the matching members of its smallest set; systems as `Box<dyn System>` run in their declared order.
// The systems are handed the world as `&mut` on each call rather than holding a shared reference to it, which is
// how Rust writes what Froglet shares: no `Rc<RefCell<_>>` is needed.

#[derive(Clone, Copy, Default)]
struct Position {
    x: f64,
    y: f64,
}

#[derive(Clone, Copy, Default)]
struct Velocity {
    dx: f64,
    dy: f64,
}

#[derive(Clone, Copy, Default)]
struct Lifetime {
    frames: i64,
}

#[derive(Clone, Copy)]
struct Entity {
    index: usize,
    generation: i64,
}

/// The entities holding one component: members packed, `positions[slot]` its position in members plus one, or 0.
#[derive(Default)]
struct Column {
    members: Vec<usize>,
    positions: Vec<usize>,
}

impl Column {
    fn holds(&self, index: usize) -> bool {
        self.positions.get(index).is_some_and(|&position| position != 0)
    }

    fn insert(&mut self, index: usize) -> bool {
        if self.positions.len() <= index {
            self.positions.resize(index + 1, 0);
        }
        if self.positions[index] != 0 {
            return false;
        }
        self.members.push(index);
        self.positions[index] = self.members.len();
        true
    }

    fn erase(&mut self, index: usize) -> bool {
        if !self.holds(index) {
            return false;
        }
        let at = self.positions[index] - 1;
        let moved = self.members.pop().expect("a held index has a member");
        if moved != index {
            self.members[at] = moved;
            self.positions[moved] = at + 1;
        }
        self.positions[index] = 0;
        true
    }
}

const PLACED: usize = 0;
const MOVING: usize = 1;
const MORTAL: usize = 2;

#[derive(Default)]
struct Swarm {
    generations: Vec<i64>,
    living: Vec<bool>,
    born: Vec<i64>,
    vacant: Vec<usize>,
    columns: [Column; 3],
    capacity: usize,
    population: i64,
    changes: i64,
    positions: Vec<Position>,
    velocities: Vec<Velocity>,
    lifetimes: Vec<Lifetime>,
    seed: i64,
    spawned: i64,
    expired: i64,
}

impl Swarm {
    fn new() -> Self {
        Swarm { seed: 2026, ..Default::default() }
    }

    fn grow(&mut self, capacity: usize) {
        self.positions.resize(capacity, Position::default());
        self.velocities.resize(capacity, Velocity::default());
        self.lifetimes.resize(capacity, Lifetime::default());
    }

    fn spawn(&mut self) -> Entity {
        self.changes += 1;
        let index = match self.vacant.pop() {
            Some(index) => {
                self.living[index] = true;
                self.born[index] = self.changes;
                index
            }
            None => {
                let index = self.capacity;
                self.capacity += 1;
                self.generations.push(1);
                self.living.push(true);
                self.born.push(self.changes);
                self.grow(self.capacity);
                index
            }
        };
        self.population += 1;
        Entity { index, generation: self.generations[index] }
    }

    fn is_alive(&self, entity: Entity) -> bool {
        entity.index < self.capacity && self.living[entity.index] && self.generations[entity.index] == entity.generation
    }

    fn despawn(&mut self, entity: Entity) -> bool {
        if !self.is_alive(entity) {
            return false;
        }
        let index = entity.index;
        for column in &mut self.columns {
            column.erase(index);
        }
        self.changes += 1;
        self.generations[index] += 1;
        self.living[index] = false;
        self.vacant.push(index);
        self.population -= 1;
        true
    }

    fn attach(&mut self, entity: Entity, column: usize) -> bool {
        if !self.is_alive(entity) || !self.columns[column].insert(entity.index) {
            return false;
        }
        self.changes += 1;
        true
    }

    fn entity_at(&self, index: usize) -> Entity {
        Entity { index, generation: self.generations[index] }
    }

    fn random(&mut self, bound: i64) -> i64 {
        self.seed = (self.seed * 1103515245 + 12345) % 2147483648;
        (self.seed / 65536) % bound
    }

    fn launch(&mut self) -> Entity {
        let particle = self.spawn();
        let row = particle.index;
        let x = self.random(1024) as f64;
        let y = self.random(1024) as f64;
        self.positions[row] = Position { x, y };
        let dx = (self.random(129) - 64) as f64;
        let dy = (self.random(129) - 64) as f64;
        self.velocities[row] = Velocity { dx, dy };
        self.lifetimes[row] = Lifetime { frames: 8 + self.random(48) };
        self.attach(particle, PLACED);
        self.attach(particle, MOVING);
        self.attach(particle, MORTAL);
        self.spawned += 1;
        particle
    }
}

/// The entities holding every one of a set of components; `begin` snapshots the slots of those that match now.
struct Query {
    columns: Vec<usize>,
    rows: Vec<usize>,
}

impl Query {
    fn new(columns: &[usize]) -> Self {
        Query { columns: columns.to_vec(), rows: Vec::new() }
    }

    fn begin(&mut self, world: &Swarm) {
        self.rows.clear();
        let Some(&walked) = self.columns.iter().min_by_key(|&&column| world.columns[column].members.len()) else {
            return;
        };
        for &index in &world.columns[walked].members {
            if self.columns.iter().all(|&column| column == walked || world.columns[column].holds(index)) {
                self.rows.push(index);
            }
        }
    }
}

trait System {
    fn run(&mut self, swarm: &mut Swarm);
}

struct Spawner {
    size: i64,
}

impl System for Spawner {
    fn run(&mut self, swarm: &mut Swarm) {
        while swarm.population < self.size {
            swarm.launch();
        }
    }
}

struct Movement {
    moving: Query,
}

impl System for Movement {
    fn run(&mut self, swarm: &mut Swarm) {
        let step = 0.015625;
        self.moving.begin(swarm);
        for &row in &self.moving.rows {
            let p = swarm.positions[row];
            let v = swarm.velocities[row];
            let mut x = p.x + v.dx * step;
            let mut y = p.y + v.dy * step;
            let mut dx = v.dx;
            let mut dy = v.dy;
            if x < 0.0 {
                x = -x;
                dx = -dx;
            } else if x >= 1024.0 {
                x = 2047.0 - x;
                dx = -dx;
            }
            if y < 0.0 {
                y = -y;
                dy = -dy;
            } else if y >= 1024.0 {
                y = 2047.0 - y;
                dy = -dy;
            }
            swarm.positions[row] = Position { x, y };
            if dx != v.dx || dy != v.dy {
                swarm.velocities[row] = Velocity { dx, dy };
            }
        }
    }
}

struct Aging {
    aging: Query,
}

impl System for Aging {
    fn run(&mut self, swarm: &mut Swarm) {
        self.aging.begin(swarm);
        for &row in &self.aging.rows {
            let left = swarm.lifetimes[row].frames - 1;
            if left <= 0 {
                let entity = swarm.entity_at(row);
                swarm.despawn(entity);
                swarm.expired += 1;
            } else {
                swarm.lifetimes[row] = Lifetime { frames: left };
            }
        }
    }
}

#[derive(Default)]
struct Schedule {
    systems: Vec<Box<dyn System>>,
    #[allow(dead_code)]
    frames: i64,
}

impl Schedule {
    fn add(mut self, system: Box<dyn System>) -> Self {
        self.systems.push(system);
        self
    }

    fn run(&mut self, swarm: &mut Swarm) {
        for system in &mut self.systems {
            system.run(swarm);
        }
        self.frames += 1;
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut swarm = Swarm::new();
    let mut schedule = Schedule::default()
        .add(Box::new(Spawner { size: 256 }))
        .add(Box::new(Movement { moving: Query::new(&[PLACED, MOVING]) }))
        .add(Box::new(Aging { aging: Query::new(&[MORTAL]) }));
    for _ in 0..iterations {
        schedule.run(&mut swarm);
    }
    let mut quadrant: i64 = 0;
    for &index in &swarm.columns[PLACED].members {
        let p = swarm.positions[index];
        if p.x < 512.0 && p.y < 512.0 {
            quadrant += 1;
        }
    }
    swarm.spawned * 1000000 + swarm.expired * 1000 + quadrant
}
