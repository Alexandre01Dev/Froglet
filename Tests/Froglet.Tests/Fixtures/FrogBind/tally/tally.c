#include "tally.h"

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

struct tally {
    char *name;
    int64_t values[TALLY_MAX_VALUES];
    size_t count;
};

int tally_open(const char *name, tally **out) {
    if (out == NULL)
        return TALLY_MISUSE;
    *out = NULL;
    if (name == NULL)
        return TALLY_MISUSE;
    tally *t = calloc(1, sizeof *t);
    if (t == NULL)
        return TALLY_FULL;
    t->name = malloc(strlen(name) + 1);
    if (t->name == NULL) {
        free(t);
        return TALLY_FULL;
    }
    strcpy(t->name, name);
    *out = t;
    return TALLY_OK;
}

void tally_close(tally *t) {
    if (t == NULL)
        return;
    free(t->name);
    free(t);
}

int tally_add(tally *t, const int64_t *values, size_t count) {
    if (t->count + count > TALLY_MAX_VALUES)
        return TALLY_FULL;
    memcpy(t->values + t->count, values, count * sizeof *values);
    t->count += count;
    return TALLY_OK;
}

int64_t tally_sum(tally *t) {
    int64_t sum = 0;
    for (size_t i = 0; i < t->count; i++)
        sum += t->values[i];
    return sum;
}

tally_stats tally_stats_of(tally *t) {
    tally_stats stats = { (int32_t)t->count, tally_sum(t), 0.0 };
    if (t->count > 0)
        stats.mean = (double)stats.sum / (double)t->count;
    return stats;
}

int tally_min_max(tally *t, int64_t *min, int64_t *max) {
    if (t->count == 0)
        return TALLY_EMPTY;
    *min = *max = t->values[0];
    for (size_t i = 1; i < t->count; i++) {
        if (t->values[i] < *min) *min = t->values[i];
        if (t->values[i] > *max) *max = t->values[i];
    }
    return TALLY_OK;
}

const char *tally_name(tally *t) { return t->name; }

char *tally_describe(tally *t) {
    char *text = malloc(64);
    if (text != NULL)
        snprintf(text, 64, "%s: %zu values", t->name, t->count);
    return text;
}

void tally_string_free(char *text) { free(text); }

int tally_printf(tally *t, const char *format, ...) {
    va_list arguments;
    va_start(arguments, format);
    int written = vprintf(format, arguments);
    va_end(arguments);
    (void)t;
    return written;
}

int tally_each(tally *t, void (*visit)(int64_t value)) {
    for (size_t i = 0; i < t->count; i++)
        visit(t->values[i]);
    return TALLY_OK;
}
