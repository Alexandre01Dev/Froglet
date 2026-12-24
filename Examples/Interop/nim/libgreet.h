#pragma once
#include <stdint.h>

/** Says hello, loudly. The text is there until the next call. */
const char *greet(const char *name);

/** The nth number of Fibonacci. */
int64_t fib(int64_t n);
