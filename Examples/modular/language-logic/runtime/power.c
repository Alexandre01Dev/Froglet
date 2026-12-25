#include "power.h"
int64_t power(int64_t base, int64_t exponent) {
    int64_t result = 1;
    for (int64_t i = 0; i < exponent; i++) result *= base;
    return result;
}
