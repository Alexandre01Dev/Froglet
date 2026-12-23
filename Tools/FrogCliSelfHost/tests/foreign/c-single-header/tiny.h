#ifndef TINY_H
#define TINY_H
/** A library in one header: one .c file says TINY_IMPLEMENTATION before it. */
int tiny_square(int n);
#endif
#ifdef TINY_IMPLEMENTATION
int tiny_square(int n) { return n * n; }
#endif
