#include "pool.h"
#include <stdlib.h>
struct Pool { int hands; };
Pool *pool_new(int hands) { Pool *pool = malloc(sizeof *pool); pool->hands = hands; return pool; }
void pool_free(Pool *pool) { free(pool); }
int work(Pool *pool, int hours) { return pool ? pool->hands * hours : hours; }
int labour(Pool *pool, int hours) { return work(pool, hours); }
int pool_open(int hands, Pool **out) { *out = pool_new(hands); return 0; }
