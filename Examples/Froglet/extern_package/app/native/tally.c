#include <stdint.h>
#include <stdlib.h>
#include <string.h>

/* The mean of `count` values. `count` is not 0: the binding checks it. */
double tally_mean(const double *values, size_t count) {
    double total = 0.0;
    for (size_t i = 0; i < count; i++)
        total += values[i];
    return total / (double)count;
}

/* Sorts `count` numbers where they are. */
void tally_sort(int32_t *numbers, int32_t count) {
    for (int32_t i = 1; i < count; i++) {
        int32_t held = numbers[i], at = i;
        while (at > 0 && numbers[at - 1] > held) {
            numbers[at] = numbers[at - 1];
            at--;
        }
        numbers[at] = held;
    }
}

/* A word for a mean, which the caller frees with tally_free; NULL for a mean that has none. */
char *tally_word(double mean) {
    return mean != mean ? NULL : strdup(mean < 10.0 ? "low" : "high");
}

void tally_free(void *text) { free(text); }
