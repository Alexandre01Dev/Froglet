#include "late.h"
#include <stdlib.h>

static void (*end_f)(int, void *);
static void *end_user;
static void at_the_end(void) { end_f(42, end_user); }
void on_end(void (*f)(int code, void *user), void *user) { end_f = f; end_user = user; atexit(at_the_end); }
