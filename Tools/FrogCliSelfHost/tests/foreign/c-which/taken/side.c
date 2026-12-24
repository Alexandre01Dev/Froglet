#include "store.h"
int store_side(int value) { return 4 * value; }
#ifdef STORE_TEST
int main(void) { return store_side(1) != 4; }
#endif
