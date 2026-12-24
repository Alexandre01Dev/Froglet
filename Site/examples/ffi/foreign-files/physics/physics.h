#ifndef PHYSICS_H
#define PHYSICS_H

/** The pull of the Earth, in metres per second squared. */
#define GRAVITY 9.81

/** A point of the plane, or a speed. */
typedef struct { double x, y; } Vec2;

/** Where a falling thing is `dt` seconds later.
 *  @param speed its speed, which grows downwards */
Vec2 step(Vec2 at, Vec2 *speed, double dt);

/** The mean of some numbers. */
double mean(const double *values, int count);

#endif
