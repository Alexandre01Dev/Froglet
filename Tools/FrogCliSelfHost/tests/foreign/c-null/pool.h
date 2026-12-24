#include <stddef.h>
typedef struct Pool Pool;
Pool *pool_new(int hands);
void pool_free(Pool *pool);
/** Does the work, alone when there is no pool. */
int work(Pool *_Nullable pool, int hours);
/** The same, of a header that says nothing. */
int labour(Pool *pool, int hours);
static inline int labour_alone(int hours) { return labour(NULL, hours); }
/** Makes one, and leaves it in `out`. */
int pool_open(int hands, Pool **out);
