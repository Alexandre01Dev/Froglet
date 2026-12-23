/* The shapes of phases.flet in C. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define COUNT 1000000l
typedef struct Row { long id, size; } Row;
typedef struct Wide { long a, b, c, d; } Wide;

static void mark(const char *name) {
    printf("@%s\n", name);
    for (int i = 0; i < 4000; i++) puts("................................................................");
    fflush(stdout);
}
static void *grown(void *items, size_t count, size_t *capacity, size_t bytes) {
    return count < *capacity ? items : realloc(items, (*capacity = *capacity ? *capacity * 2 : 4) * bytes);
}
static void ints(void) {
    long *all = NULL;
    size_t capacity = 0;
    for (long i = 0; i < COUNT * 8; i++) { all = grown(all, (size_t)i, &capacity, sizeof *all); all[i] = i; }
    mark("full");
    free(all);
    mark("cleared");
}
static void objects(void) {
    Row **all = NULL;
    size_t capacity = 0;
    for (long i = 0; i < COUNT; i++) { all = grown(all, (size_t)i, &capacity, sizeof *all); *(all[i] = malloc(sizeof(Row))) = (Row){ i, i }; }
    mark("full");
    for (long i = 0; i < COUNT; i++) free(all[i]);
    mark("cleared");
    for (long i = 0; i < COUNT; i++) *(all[i] = malloc(sizeof(Row))) = (Row){ i, i };
    mark("refilled");
    for (long i = 0; i < COUNT; i++) free(all[i]);
    free(all);
}
static void texts(void) {
    char **all = NULL, text[32];
    size_t capacity = 0;
    for (long i = 0; i < COUNT; i++) {
        all = grown(all, (size_t)i, &capacity, sizeof *all);
        snprintf(text, sizeof text, "item %ld", i);
        all[i] = strdup(text);
    }
    mark("full");
    for (long i = 0; i < COUNT; i++) free(all[i]);
    free(all);
    mark("cleared");
}
static void wide(void) {
    Wide **all = NULL;
    size_t capacity = 0;
    for (long i = 0; i < COUNT; i++) { all = grown(all, (size_t)i, &capacity, sizeof *all); *(all[i] = malloc(sizeof(Wide))) = (Wide){ i, i, i, i }; }
    mark("other");
    for (long i = 0; i < COUNT; i++) free(all[i]);
    free(all);
}

int main(int count, char **arguments) {
    const char *shape = count > 1 ? arguments[1] : "";
    if (strcmp(shape, "ints") == 0) ints();
    else if (strcmp(shape, "objects") == 0) objects();
    else if (strcmp(shape, "texts") == 0) texts();
    else mark("nothing");
    mark("dropped");
    wide();
    mark("end");
}
