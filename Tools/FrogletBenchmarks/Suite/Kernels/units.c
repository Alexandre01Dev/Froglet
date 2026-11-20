/* units, idiomatic: a Duration is a double of seconds and an Angle a double of radians, which is what
   Froglet erases them to. The literals are normalised exactly as the lexer does — `16ms` is 16 / 1000.0
   and `3deg` is 3 * (pi / 180) — so the constants have the same bits. */
#include "froglet-rt.h"

#define HAND_PI 3.14159265358979323846

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    double elapsed = 0 / 1000.0;
    double step = 16 / 1000.0;
    double heading = 0 * (HAND_PI / 180.0);
    const double second = 1.0;
    const double three_degrees = 3 * (HAND_PI / 180.0);
    const double full_turn = 360 * (HAND_PI / 180.0);
    int64_t ticks = 0;
    int64_t turns = 0;
    for (int64_t index = 0; index < iterations; index++) {
        elapsed = elapsed + step;
        heading = heading + three_degrees;
        if (elapsed >= second) {
            ticks = froglet_add_i64(ticks, 1, status);
            elapsed = elapsed - second;
        }
        if (heading >= full_turn) {
            turns = froglet_add_i64(turns, 1, status);
            heading = heading - full_turn;
        }
        if (froglet_failed(status))
            return 0;
    }
    return froglet_add_i64(froglet_mul_i64(ticks, 1000, status), turns, status);
}
