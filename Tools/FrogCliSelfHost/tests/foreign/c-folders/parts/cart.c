#include "cart.h"
int cart_load(int boxes) { return boxes * 10; }
#ifdef __clang__
#pragma clang diagnostic ignored "-Wdeprecated-non-prototype"
#endif
int cart_push(boxes, meters) int boxes; int meters; { return cart_load(boxes) + cart_turns (meters) + wheel_creaks(meters); }
