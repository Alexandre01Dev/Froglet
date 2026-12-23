/** The pull of the Earth. */
#define GRAVITY 9.81

/** A point of the plane. */
typedef struct { double x, y; } Vec2;

/** A world: only its functions know what it holds. */
typedef struct World World;

/** Where a falling thing is.
 *  @param at where it was
 *  @return where it is `dt` seconds later */
Vec2 step(Vec2 at, Vec2 *speed, double dt);
World *world_new(void);
void world_free(World *world);
/** Writes a line. */
int log_all(const char *format, ...);
