/* float, idiomatic: the same doubles, the same operations in the same order, and the division checked as
   Froglet checks it. Contraction is off so that `a * b + c` is two roundings, as on every other column —
   the checksum is the result's bit pattern, and a fused multiply-add would change it. */
#pragma STDC FP_CONTRACT OFF
#include "froglet-rt.h"

double hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    double x = 1.0;
    double v = 0.0;
    double energy = 0.0;
    double dt = 0.0078125;
    for (int64_t index = 0; index < iterations; index++) {
        double force = 0.0 - froglet_div_f64(x, 1.0 + x * x, status);
        v = v + force * dt;
        x = x + v * dt;
        energy = energy + (v * v + x * x) * 0.5;
        if (froglet_failed(status))
            return 0;
    }
    return energy + x;
}
