# core.ecs — an entity-component-system in pure Froglet

`core.ecs` is FrogEngine's ECS written in Froglet itself (LILYFRAME_PLAN.md, Part G), so game code built on it
runs wherever Froglet runs: the VM, typed IL, the native C backend, and later WASM. The C# `Core/ECS` was the model;
nothing here calls it.

| File | What it is |
|---|---|
| `ecs.flet` | The runtime: `Entity`, `World`, `Column`, `Query`, `System`, `Schedule`. Plain Froglet, no sugar. |
| `core-ecs/froglet-package.json` | The `core.ecs` feature: the `system`, `component` and `query` syntax. |
| `main.flet` | The demo: 2 000 particles with a position, a velocity and a lifetime, despawned and replaced. |
| `project.pad` | The demo project, which is also how a project uses the package. |

```bash
frog run main.flet --vm
```

```bash
frog run main.flet --il
```

```bash
frog run main.flet --native
```

The three print the same five lines (`--native` compiles `main` and prints what it returns; the VM and IL run the
file, whose last line prints it).

## Sparse components and nested queries

Run `frog run sparse.flet --vm` from this directory, or use `--il` or `--native`.
The example registers 80 unused columns and keeps only two strings in `Labels.values`.
It uses `positions[slot] - 1` to find a packed value. Erasing moves the last value
into the hole, exactly as `Column.erase` does for membership. Recompute the packed
index after structural changes. The slot-to-position table is still sparse.

`IndexedWorld` keeps an extra list of column references per slot. Despawn visits only
the attached columns. Detach now scans the slot's list, so this tradeoff suits worlds
with many columns and few components per entity. Use `attach` and `detach` on the world
for every membership change. Direct `insert` and `erase` bypass the index.

`query.begin()` reuses the query's row buffer. Use `var inner = query.snapshot()` and
`while (inner.next())` to walk independently while keeping the outer cursor and its
original generation check. A replacement in a reused slot belongs only to the new snapshot.

## Using it

```text
include std
package core-ecs            # the folder holding froglet-package.json
feature core.ecs
```

```flet
use core.ecs;
import ecs.*;

record Position { x: Float, y: Float }
record Velocity { dx: Float, dy: Float }

class Swarm extends World {
    component Position positions;    // List<Position>: the row of entity e is positions[e.index]
    component Velocity velocities;
    Column placed;                    // which entities hold a Position
    Column moving;

    init() {
        this.placed = this.column("Position");
        this.moving = this.column("Velocity");
    }

    // Called when the slot map grows: every typed column must have `capacity` rows.
    override fun grow(capacity: Int): Void {
        while (this.positions.length < capacity) {
            this.positions.add(Position(x: 0.0, y: 0.0));
            this.velocities.add(Velocity(dx: 0.0, dy: 0.0));
        }
    }
}

system Movement {
    Swarm swarm;
    query both;

    init(swarm: Swarm) {
        this.swarm = swarm;
        this.both = swarm.query([swarm.placed, swarm.moving]);
    }

    fun run(): Void {
        List<Position> positions = this.swarm.positions;
        List<Velocity> velocities = this.swarm.velocities;
        for (row in this.both.begin()) {
            Position p = positions[row];
            Velocity v = velocities[row];
            positions[row] = Position(x: p.x + v.dx * 0.015625, y: p.y + v.dy * 0.015625);
        }
    }
}

Swarm swarm = Swarm();
Entity e = swarm.spawn();
swarm.positions[e.index] = Position(x: 0.0, y: 0.0);
swarm.attach(e, swarm.placed);
Schedule schedule = Schedule();
schedule.add(Movement(swarm));
schedule.run();
```

A package installed by `frog` lives in `.frog/packages/<name>/`; the same lines then read
`package .frog/packages/ecs/core-ecs`, and `import ecs.*` finds `ecs.flet` in the package folder.

## The syntax and what it lowers to

| Written | Lowered to | Where |
|---|---|---|
| `system Name { members }` | `class Name : System { members }` | top level |
| `component Type name;` | `List<Type> name;` (an empty list by default) | a class body: the world |
| `query name;` | `Query name;` (assigned in `init`, or `FLET1433`) | a class body: a system |

Each records a metadata entry (`core.ecs.system`, `core.ecs.component`, `core.ecs.query`) naming its target, which
tools read from `FletCompilationResult.ExtensionMetadata`. Without `use core.ecs` the keywords are `FLET1709`;
`component` and `query` outside a class body are `FLET1710`. Everything after lowering is ordinary Froglet, checked
by the ordinary checker: a system without `run()` does not implement `System`.

## The runtime

**`Entity`** — a record `{ index: Int, generation: Int }`. `index` is the entity's slot and its row in every typed
column; `generation` tells it from an earlier entity of the same slot.

**`World`** — subclass it. `spawn(): Entity`, `despawn(e): Bool`, `isAlive(e): Bool`, `attach(e, column): Bool`,
`detach(e, column): Bool`, `has(e, column): Bool`, `column(name): Column` (created and registered on first use),
`query(columns): Query`, `entityAt(index): Entity`, and the counters `capacity` (slots ever allocated), `population`
(live entities) and `changes`. Override `grow(capacity)`. Every operation on a stale handle returns `false`.

**`Column`** — the entities holding one component: a sparse set (`members`, packed; `positions`, slot to position
plus one). `name`, `count()`, `holds(index)`.

**`Query`** — `begin(): List<Int>` snapshots the slots of the entities that match now and returns them; `next()`
walks the snapshot (setting `row`), `live(row)` re-checks one slot, `entity()`, `count()`, `driver()`.

**`System`** — `interface { fun run(): Void; }`. **`Schedule`** — `add(system): Schedule` (chainable), `run()` (every
system once, in the order added), `frames`.

### Changes while a query iterates

Every change takes effect at once; there is no command buffer and no lock. A query walks the snapshot `begin()`
took, so:

- an entity spawned during an iteration, or one that gained the last of its components then, is **not visited**;
- `next()` skips the entities of the snapshot that, when it reaches them, are despawned, no longer hold every
  component, or whose slot was recycled by a spawn — so an entity is **never visited after it was despawned or lost
  a component**;
- a `for (row in query.begin())` loop is the fast form: it may despawn, detach or attach **the entity it stands on**
  and spawn new ones freely; if it changes *other* entities of the snapshot it calls `query.live(row)` first, which
  gives the same guarantee as `next()`;
- breaking out of a loop early is always safe.

The tests in `Tests/Froglet.Tests/EcsPackageTests.cs` pin each of these on the three tiers.

## Decisions

- **Components are records**, stored in typed `List`s. Natively a record in a list is an inline C struct: the
  movement loop over records ran at 1.2x hand-written C, over class instances at 4.9x. Structs in lists are not
  native yet.
- **Rows are entity slots**, so rows never move and the library never copies a value whose type it cannot name.
  The price: a component's list has a row for every slot, used or not. Membership is a separate sparse set per
  component, so queries still walk only members.
- **Generational handles over a slot map** (generations, living flags, a free list reused last-freed-first). The std
  `SlotMap` is not native, and these handles also name rows.
- **Queries walk their smallest column** (`driver()`) and test the others through their slot tables.
- **Snapshot iteration with a change counter**: `begin()` filters once; `next()`/`live()` re-check only after a
  spawn, despawn, attach or detach somewhere in the world. Every change applies at once, so nothing has to be
  flushed, and nothing breaks when a loop exits early.
- **Systems are objects implementing `System`**, constructed with what they need; a `Schedule` runs them in the
  order they were added. No phases or dependency graph yet.
- **The feature only needs `declarative`**: it lowers through templates and registers nothing at run time, so the
  project line is `feature core.ecs` (the spec's `feature core.ecs runtime` example predates a pure-Froglet ECS). It
  does not require `include core`: it does not use the engine.
- The package and its demo share this folder, because `package` paths and source imports both resolve inside the
  project.

## What the extension mechanism cannot express (no compiler change was made)

The sugar is thinner than the roadmap's `component`/`system`/`query` because the declarative lowering cannot say
more:

1. **No record lowering.** Templates produce `class`, `struct`, `global`, `function`, `expressionStatement` or
   `passthrough`, so `component Position { x: Float, y: Float }` cannot declare the record; it would have to be a
   class (4.9x slower natively) or a struct (not native in lists).
2. **No generated bodies.** A class template adds fields but no methods or constructor code, and a `function`
   template takes its body from a capture and has no return type. So the per-component glue — the `grow()` line, the
   `Column` made in `init()` — and any query loop cannot be generated.
3. **No `extends`** in class templates (the base type is always null), so there is no `world Swarm { … }` for
   `class Swarm extends World`.
4. **Expression templates are tiny**: `call` takes a literal name (no `{capture}`), and there is no member access,
   index, assignment, lambda or named-argument construction, so `swarm.query([swarm.placed, swarm.moving])` cannot
   be built; and generated instance field defaults must be literals or empty collections anyway (`FLET1405`; a
   static field's may now be any expression, assigned when the module starts).
5. **A repeated capture interpolates only its first value** in one template; since 2026-12-10 `forEach` repeats a
   field or a declaration once per value and `enum` takes one variant per value, but a single expression still
   cannot list them all, so `query moving: Position, Velocity` cannot become one call; metadata values are static
   strings.
6. A `passthrough` records the syntax id, not the declared name, as metadata target for a record.

Any one of these would make the sugar real: a lowering template that splices manifest-provided Froglet source with
`{capture}` placeholders (source-mapped to the extension node), or generic classes plus native monomorphisation,
which would make a typed `Column<T>` writable once and the glue unnecessary.

## Performance

The suite kernel `ecs` (`Tools/FrogletBenchmarks/Suite/Kernels/ecs.flet`, the runtime above verbatim plus the demo's
systems on 256 particles for 40 frames) against its hand-written C (`ecs.c`, the same data structures):

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel ecs
```

Apple M1 Pro, 2026-11-21, 3 runs × (3 warm-ups + 7 samples), under heavy load from other builds (load average
50–88), so read the ratios rather than the times:

| Column | Median | Allocated | vs hand C |
|---|---|---|---|
| C# (records, `List`s, an interface per system) | 0.265 ms | 685 KB | 2.76x |
| Froglet VM | 35.6 ms | 2.26 MB | 363x |
| Froglet typed IL | 1.12 ms | 1.01 MB | 11.8x |
| Froglet native C | 0.194 ms | 62 KB | **2.02x** |
| C by hand | 0.096 ms | — | 1.00x |

**Native is 2.0x the hand-written C, not the 1.3x aimed for.** It started at 10.8x; the library's hot paths were
rewritten for the backend (a filtered snapshot and a change counter instead of a per-entity re-check, the walked
column never re-tested, fields read into locals once per call, `for` over the snapshot instead of a call per entity),
and the C and C# counterparts were changed to the same algorithm each time. What remains is the emitter, not the
algorithm: per entity the native code spends its time in `froglet_assign` (every reference field read is a retain
and a release, even where a borrow would do), a receiver class check on every field access, out-of-line
`froglet_retain` and `froglet_list_reserve_one` calls, and bounds and iteration-version checks that hand C does not
make. Profiled, `Query.begin` costs what the C's does; movement is 1.5x; spawning and despawning (method calls on
objects with list fields) are where most of the gap is. Closing it needs those emitter changes, chiefly borrowed
field reads.
