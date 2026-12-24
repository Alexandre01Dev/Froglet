#ifndef PHYSICS_H
#define PHYSICS_H
#include <stddef.h>
#include <stdbool.h>
#include <stdint.h>

/* The pull of the Earth, in m/s2. */
#define GRAVITY 9.81
#define MAX_BODIES 16

/** A point of the plane. */
typedef struct Vec2 { double x, y; } Vec2;

/** A named body: a struct that holds a struct, a text and an array. */
typedef struct { const char *name; Vec2 at; float color[3]; bool fixed; } Body;

/** A world of bodies: only its functions know what it holds. */
typedef struct World World;

/** One step of a falling body.
 *  @param at where it is
 *  @return where it is after dt */
Vec2 step(Vec2 at, Vec2 speed, double dt);
double mean(const double *values, size_t count);
/** Doubles every number in place. */
void twice(int32_t *values, int count);
/** The largest and the smallest. */
bool range(const double *values, size_t count, double *low, double *high);
char *greeting_new(const char *name);
void push(Vec2 *at, const Vec2 *by);
World *world_new(void);
void world_free(World *world);
int world_add(World *world, Body body);
Body world_body(const World *world, int index);
/** Calls `each` for every body. */
void world_each(const World *world, void (*each)(void *user, const char *name, double height), void *user);
int worlds_alive(void);
void sort_by(double *values, size_t count, int (*compare)(double a, double b));
int log_all(const char *format, ...);
#endif
