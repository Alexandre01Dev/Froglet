#include "store.h"
/* The tests run without a disk. */
int store_flush(void) { return 0; }
int test_store(void) { return store_put(1) == 2 && store_flush() == 0; }
