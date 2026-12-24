#include "store.h"
int store_put(int value) { return value + 1; }
#ifdef STORE_OF_ANOTHER_SYSTEM
int store_time(void) { return 32; }
#endif
