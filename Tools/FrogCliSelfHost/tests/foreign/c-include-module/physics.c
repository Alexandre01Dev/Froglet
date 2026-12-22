#include "physics.h"

Vec2 step(Vec2 at, Vec2 *speed, double dt) {
    speed->y -= GRAVITY * dt;
    return (Vec2){ at.x + speed->x * dt, at.y + speed->y * dt };
}

double mean(const double *values, int count) {
    double sum = 0;
    for (int k = 0; k < count; k++) sum += values[k];
    return count > 0 ? sum / count : 0;
}
