#ifndef CART_H
#define CART_H
#include "wheel.h"
/* cart.c defines the first two, and only calls the third, which another file defines. */
int cart_load(int boxes);
int cart_push(int boxes, int meters);
int cart_turns(int meters);
#endif
