/* enums, idiomatic: a payload enum is a tagged union passed by value, a plain enum is a C enum, and match is
   a switch. */
#include "froglet-rt.h"

typedef enum ShapeTag { SHAPE_CIRCLE, SHAPE_RECT, SHAPE_EMPTY } ShapeTag;

typedef struct ShapeValue {
    ShapeTag tag;
    int64_t first;
    int64_t second;
} ShapeValue;

typedef enum Direction { NORTH, EAST, SOUTH, WEST } Direction;

static int64_t area(ShapeValue shape, FrogletStatus *status) {
    switch (shape.tag) {
    case SHAPE_CIRCLE:
        return froglet_mul_i64(froglet_mul_i64(3, shape.first, status), shape.first, status);
    case SHAPE_RECT:
        return froglet_mul_i64(shape.first, shape.second, status);
    case SHAPE_EMPTY:
    default:
        return 0;
    }
}

static Direction turn(Direction direction) {
    switch (direction) {
    case NORTH: return EAST;
    case EAST: return SOUTH;
    case SOUTH: return WEST;
    case WEST:
    default: return NORTH;
    }
}

static int64_t ordinal(Direction direction) {
    switch (direction) {
    case NORTH: return 0;
    case EAST: return 1;
    case SOUTH: return 2;
    case WEST:
    default: return 3;
    }
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    Direction heading = NORTH;
    for (int64_t index = 0; index < iterations; index++) {
        ShapeValue shape;
        switch (index % 3) {
        case 0: shape = (ShapeValue){ SHAPE_CIRCLE, index % 13, 0 }; break;
        case 1: shape = (ShapeValue){ SHAPE_RECT, index % 7, index % 11 }; break;
        default: shape = (ShapeValue){ SHAPE_EMPTY, 0, 0 }; break;
        }
        checksum = froglet_add_i64(
            checksum, froglet_add_i64(area(shape, status), ordinal(heading), status), status);
        heading = turn(heading);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
