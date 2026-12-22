#include "physics.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

struct World { Body bodies[MAX_BODIES]; char names[MAX_BODIES][32]; int count; };
static int alive = 0;

Vec2 step(Vec2 at, Vec2 speed, double dt) {
    Vec2 next = { at.x + speed.x * dt, at.y + speed.y * dt - GRAVITY * dt * dt / 2 };
    return next;
}
double mean(const double *values, size_t count) {
    double sum = 0;
    for (size_t i = 0; i < count; i++) sum += values[i];
    return count ? sum / (double)count : 0;
}
void twice(int32_t *values, int count) { for (int i = 0; i < count; i++) values[i] *= 2; }
bool range(const double *values, size_t count, double *low, double *high) {
    if (count == 0) return false;
    *low = *high = values[0];
    for (size_t i = 1; i < count; i++) { if (values[i] < *low) *low = values[i]; if (values[i] > *high) *high = values[i]; }
    return true;
}
char *greeting_new(const char *name) {
    char *text = malloc(64);
    snprintf(text, 64, "Bonjour %s \xF0\x9F\x90\xB8", name ? name : "personne");
    return text;
}
void push(Vec2 *at, const Vec2 *by) { at->x += by->x; at->y += by->y; }
World *world_new(void) { alive++; return calloc(1, sizeof(World)); }
void world_free(World *world) { alive--; free(world); }
int world_add(World *world, Body body) {
    if (world->count == MAX_BODIES) return -1;
    int at = world->count++;
    snprintf(world->names[at], sizeof world->names[at], "%s", body.name ? body.name : "");
    body.name = world->names[at];
    world->bodies[at] = body;
    return at;
}
Body world_body(const World *world, int index) { return world->bodies[index]; }
void world_each(const World *world, void (*each)(void *user, const char *name, double height), void *user) {
    for (int i = 0; i < world->count; i++) each(user, world->bodies[i].name, world->bodies[i].at.y);
}
int worlds_alive(void) { return alive; }
void sort_by(double *values, size_t count, int (*compare)(double a, double b)) {
    for (size_t i = 0; i < count; i++) for (size_t j = i + 1; j < count; j++)
        if (compare(values[i], values[j]) > 0) { double t = values[i]; values[i] = values[j]; values[j] = t; }
}
int log_all(const char *format, ...) { (void)format; return 0; }
