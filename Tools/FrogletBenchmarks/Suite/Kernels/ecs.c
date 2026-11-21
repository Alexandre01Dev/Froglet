/* ecs, idiomatic: the same entity-component-system written in C. A slot map of generations; per component a
   sparse set (packed members plus a slot-to-position table) and an array of structs indexed by slot; a query
   that snapshots the matching members of its smallest set; systems called through a table of function
   pointers in their declared order. Growable arrays double, as a Froglet List does. */
#include "froglet-rt.h"

typedef struct { double x, y; } Position;
typedef struct { double dx, dy; } Velocity;
typedef struct { int64_t frames; } Lifetime;

typedef struct { int64_t *items; int64_t count, capacity; } IntList;

static void int_list_push(IntList *list, int64_t value) {
    if (list->count == list->capacity) {
        list->capacity = list->capacity == 0 ? 4 : list->capacity * 2;
        list->items = (int64_t *)realloc(list->items, (size_t)list->capacity * sizeof(int64_t));
    }
    list->items[list->count++] = value;
}

/* The entities holding one component: members packed, positions[slot] = position in members + 1, or 0. */
typedef struct { IntList members, positions; } Column;

static bool column_holds(const Column *column, int64_t index) {
    return index < column->positions.count && column->positions.items[index] != 0;
}

static bool column_insert(Column *column, int64_t index) {
    while (column->positions.count <= index)
        int_list_push(&column->positions, 0);
    if (column->positions.items[index] != 0)
        return false;
    int_list_push(&column->members, index);
    column->positions.items[index] = column->members.count;
    return true;
}

static void column_erase(Column *column, int64_t index) {
    if (!column_holds(column, index))
        return;
    int64_t at = column->positions.items[index] - 1;
    int64_t moved = column->members.items[--column->members.count];
    if (moved != index) {
        column->members.items[at] = moved;
        column->positions.items[moved] = at + 1;
    }
    column->positions.items[index] = 0;
}

typedef struct {
    IntList generations, born, vacant;
    bool *living;
    int64_t capacity, population, rows, changes;
    Column placed, moving, mortal;
    Column *columns[3];
    Position *positions;
    Velocity *velocities;
    Lifetime *lifetimes;
    int64_t seed, spawned, expired;
} Swarm;

static void swarm_grow(Swarm *swarm) {
    if (swarm->capacity <= swarm->rows)
        return;
    int64_t rows = swarm->rows == 0 ? 4 : swarm->rows * 2;
    swarm->positions = (Position *)realloc(swarm->positions, (size_t)rows * sizeof(Position));
    swarm->velocities = (Velocity *)realloc(swarm->velocities, (size_t)rows * sizeof(Velocity));
    swarm->lifetimes = (Lifetime *)realloc(swarm->lifetimes, (size_t)rows * sizeof(Lifetime));
    swarm->living = (bool *)realloc(swarm->living, (size_t)rows * sizeof(bool));
    for (int64_t row = swarm->rows; row < rows; row++) {
        swarm->positions[row] = (Position){ 0.0, 0.0 };
        swarm->velocities[row] = (Velocity){ 0.0, 0.0 };
        swarm->lifetimes[row] = (Lifetime){ 0 };
    }
    swarm->rows = rows;
}

static int64_t swarm_spawn(Swarm *swarm) {
    int64_t index;
    swarm->changes++;
    if (swarm->vacant.count > 0) {
        index = swarm->vacant.items[--swarm->vacant.count];
        swarm->born.items[index] = swarm->changes;
    } else {
        index = swarm->capacity++;
        int_list_push(&swarm->generations, 1);
        int_list_push(&swarm->born, swarm->changes);
        swarm_grow(swarm);
    }
    swarm->living[index] = true;
    swarm->population++;
    return index;
}

static bool swarm_alive(const Swarm *swarm, int64_t index, int64_t generation) {
    return index >= 0 && index < swarm->capacity && swarm->living[index] &&
        swarm->generations.items[index] == generation;
}

static void swarm_despawn(Swarm *swarm, int64_t index, int64_t generation) {
    if (!swarm_alive(swarm, index, generation))
        return;
    for (int column = 0; column < 3; column++)
        column_erase(swarm->columns[column], index);
    swarm->changes++;
    swarm->generations.items[index]++;
    swarm->living[index] = false;
    int_list_push(&swarm->vacant, index);
    swarm->population--;
}

static int64_t swarm_random(Swarm *swarm, int64_t bound, FrogletStatus *status) {
    swarm->seed = froglet_rem_i64(
        froglet_add_i64(froglet_mul_i64(swarm->seed, 1103515245, status), 12345, status), 2147483648LL, status);
    return froglet_rem_i64(froglet_div_i64(swarm->seed, 65536, status), bound, status);
}

static void swarm_launch(Swarm *swarm, FrogletStatus *status) {
    int64_t row = swarm_spawn(swarm);
    double x = (double)swarm_random(swarm, 1024, status);
    double y = (double)swarm_random(swarm, 1024, status);
    swarm->positions[row] = (Position){ x, y };
    double dx = (double)froglet_sub_i64(swarm_random(swarm, 129, status), 64, status);
    double dy = (double)froglet_sub_i64(swarm_random(swarm, 129, status), 64, status);
    swarm->velocities[row] = (Velocity){ dx, dy };
    swarm->lifetimes[row] = (Lifetime){ froglet_add_i64(8, swarm_random(swarm, 48, status), status) };
    int64_t generation = swarm->generations.items[row];
    for (int column = 0; column < 3; column++)
        if (swarm_alive(swarm, row, generation) && column_insert(swarm->columns[column], row))
            swarm->changes++;
    swarm->spawned++;
}

/* A query: begin() snapshots the slots of the members of its smallest set that hold every other component.
   A loop over the snapshot that changes only the entity it stands on needs no further check. */
typedef struct {
    Swarm *world;
    Column *columns[2];
    int count;
    IntList rows;
    int64_t seen;
} Query;

static void query_begin(Query *query) {
    query->rows.count = 0;
    query->seen = query->world->changes;
    Column *walked = query->columns[0];
    for (int column = 1; column < query->count; column++)
        if (query->columns[column]->members.count < walked->members.count)
            walked = query->columns[column];
    for (int64_t member = 0; member < walked->members.count; member++) {
        int64_t index = walked->members.items[member];
        bool matches = true;
        for (int column = 0; column < query->count && matches; column++)
            if (query->columns[column] != walked)
                matches = column_holds(query->columns[column], index);
        if (matches)
            int_list_push(&query->rows, index);
    }
}

typedef struct System System;

typedef struct SystemClass {
    void (*run)(System *self, FrogletStatus *status);
} SystemClass;

struct System {
    const SystemClass *klass;
    Swarm *swarm;
    Query query;
    int64_t size;
};

static void spawner_run(System *self, FrogletStatus *status) {
    while (self->swarm->population < self->size && !froglet_failed(status))
        swarm_launch(self->swarm, status);
}

static void movement_run(System *self, FrogletStatus *status) {
    (void)status;
    Swarm *swarm = self->swarm;
    const double step = 0.015625;
    query_begin(&self->query);
    for (int64_t member = 0; member < self->query.rows.count; member++) {
        int64_t row = self->query.rows.items[member];
        Position p = swarm->positions[row];
        Velocity v = swarm->velocities[row];
        double x = p.x + v.dx * step;
        double y = p.y + v.dy * step;
        double dx = v.dx, dy = v.dy;
        if (x < 0.0) {
            x = -x;
            dx = -dx;
        } else if (x >= 1024.0) {
            x = 2047.0 - x;
            dx = -dx;
        }
        if (y < 0.0) {
            y = -y;
            dy = -dy;
        } else if (y >= 1024.0) {
            y = 2047.0 - y;
            dy = -dy;
        }
        swarm->positions[row] = (Position){ x, y };
        if (dx != v.dx || dy != v.dy)
            swarm->velocities[row] = (Velocity){ dx, dy };
    }
}

static void aging_run(System *self, FrogletStatus *status) {
    Swarm *swarm = self->swarm;
    query_begin(&self->query);
    for (int64_t member = 0; member < self->query.rows.count; member++) {
        int64_t row = self->query.rows.items[member];
        int64_t left = froglet_sub_i64(swarm->lifetimes[row].frames, 1, status);
        if (left <= 0) {
            swarm_despawn(swarm, row, swarm->generations.items[row]);
            swarm->expired++;
        } else {
            swarm->lifetimes[row] = (Lifetime){ left };
        }
    }
}

static const SystemClass spawner_class = { spawner_run };
static const SystemClass movement_class = { movement_run };
static const SystemClass aging_class = { aging_run };

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Swarm swarm = { 0 };
    swarm.seed = 2026;
    swarm.columns[0] = &swarm.placed;
    swarm.columns[1] = &swarm.moving;
    swarm.columns[2] = &swarm.mortal;
    System spawner = { &spawner_class, &swarm, { 0 }, 256 };
    System movement = { &movement_class, &swarm, { &swarm, { &swarm.placed, &swarm.moving }, 2, { 0 }, 0 }, 0 };
    System aging = { &aging_class, &swarm, { &swarm, { &swarm.mortal, NULL }, 1, { 0 }, 0 }, 0 };
    System *schedule[3] = { &spawner, &movement, &aging };

    for (int64_t frame = 0; frame < iterations && !froglet_failed(status); frame++)
        for (int system = 0; system < 3; system++)
            schedule[system]->klass->run(schedule[system], status);

    int64_t quadrant = 0;
    for (int64_t member = 0; member < swarm.placed.members.count; member++) {
        Position p = swarm.positions[swarm.placed.members.items[member]];
        if (p.x < 512.0 && p.y < 512.0)
            quadrant++;
    }
    int64_t checksum = froglet_add_i64(
        froglet_add_i64(froglet_mul_i64(swarm.spawned, 1000000, status), froglet_mul_i64(swarm.expired, 1000, status),
            status),
        quadrant, status);

    free(movement.query.rows.items);
    free(aging.query.rows.items);
    for (int column = 0; column < 3; column++) {
        free(swarm.columns[column]->members.items);
        free(swarm.columns[column]->positions.items);
    }
    free(swarm.generations.items);
    free(swarm.born.items);
    free(swarm.vacant.items);
    free(swarm.living);
    free(swarm.positions);
    free(swarm.velocities);
    free(swarm.lifetimes);
    return froglet_failed(status) ? 0 : checksum;
}
