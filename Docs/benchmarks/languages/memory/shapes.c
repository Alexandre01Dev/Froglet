/* The shapes of shapes.flet as a C programmer writes them: one malloc an object, arrays that double, tables with open
 * addressing three quarters full. What C has no usual form for (sorted map, persistent collections) is left out. Nothing
 * is freed at the end: the peak is reached before. */
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define COUNT 1000000
#define PUSH(all, n, room, value) \
    do { if ((n) == (room)) { (room) = (room) ? (room) * 2 : 4; (all) = realloc((all), (room) * sizeof *(all)); } (all)[(n)++] = (value); } while (0)

typedef struct { int64_t value; } One;
typedef struct { int64_t id; double x, y; } Three;
typedef struct { bool a, b, c, d; } Flags;
typedef struct Link { int64_t value; struct Link *next; } Link;
typedef struct Tree { struct Tree *left, *right; } Tree;
typedef struct { double x, y; } Point;
typedef struct { bool has; int64_t value; } Optional;
typedef struct { const char *name; double price; int64_t count; } Item;
typedef struct { int tag; double a, b; } Shape;
typedef struct { int64_t *items; int32_t count, room; } List;
typedef struct Closure { int64_t (*run)(struct Closure *self, int64_t n); int64_t i; } Closure;
typedef struct { double priority; int64_t item; } Queued;

static Tree *build(int depth) {
    Tree *tree = malloc(sizeof *tree);
    tree->left = depth == 0 ? NULL : build(depth - 1);
    tree->right = depth == 0 ? NULL : build(depth - 1);
    return tree;
}
static int64_t add(Closure *self, int64_t n) { return n + self->i; }
static uint64_t mix(uint64_t x) { x ^= x >> 33; x *= 0xff51afd7ed558ccdull; return x ^ x >> 33; }
static uint64_t hash(const char *text) { uint64_t h = 14695981039346656037ull; for (; *text; text++) h = (h ^ (uint8_t)*text) * 1099511628211ull; return h; }

/* Int to Int, or a set of Ints (no values): keys, values and one byte of state a place, each in its array. */
typedef struct { int64_t *keys, *values; char *used; size_t count, room; } IntTable;
static IntTable int_table(size_t room, bool values) {
    return (IntTable){ malloc(room * 8), values ? malloc(room * 8) : NULL, calloc(room, 1), 0, room };
}
static void int_put(IntTable *table, int64_t key, int64_t value) {
    if ((table->count + 1) * 4 > table->room * 3) {
        IntTable wider = int_table(table->room * 2, table->values != NULL);
        for (size_t i = 0; i < table->room; i++)
            if (table->used[i])
                int_put(&wider, table->keys[i], table->values ? table->values[i] : 0);
        free(table->keys); free(table->values); free(table->used);
        *table = wider;
    }
    size_t at = mix((uint64_t)key) & (table->room - 1);
    while (table->used[at] && table->keys[at] != key)
        at = (at + 1) & (table->room - 1);
    table->count += !table->used[at];
    table->used[at] = 1;
    table->keys[at] = key;
    if (table->values)
        table->values[at] = value;
}

typedef struct { char **keys; int64_t *values; size_t count, room; } TextTable;
static void text_put(TextTable *table, char *key, int64_t value) {
    if ((table->count + 1) * 4 > table->room * 3) {
        TextTable wider = { calloc(table->room * 2, 8), malloc(table->room * 16), 0, table->room * 2 };
        for (size_t i = 0; i < table->room; i++)
            if (table->keys[i])
                text_put(&wider, table->keys[i], table->values[i]);
        free(table->keys); free(table->values);
        *table = wider;
    }
    size_t at = hash(key) & (table->room - 1);
    while (table->keys[at] && strcmp(table->keys[at], key))
        at = (at + 1) & (table->room - 1);
    table->count += !table->keys[at];
    table->keys[at] = key;
    table->values[at] = value;
}

int main(int argc, char **argv) {
    const char *what = argc > 1 ? argv[1] : "empty";
    size_t n = 0, room = 0;
    char text[160];
#define IS(name) (!strcmp(what, name))
#define EACH for (int64_t i = 0; i < COUNT; i++)
    if (IS("ints")) { int64_t *all = NULL; EACH PUSH(all, n, room, i); printf("%zu %lld\n", n, (long long)all[77]); }
    else if (IS("bools")) { bool *all = NULL; EACH PUSH(all, n, room, i % 3 == 0); printf("%zu %d\n", n, all[77]); }
    else if (IS("optionals")) { Optional *all = NULL; EACH PUSH(all, n, room, ((Optional){ i % 3 != 0, i })); printf("%zu %lld\n", n, (long long)all[77].value); }
    else if (IS("points")) { Point *all = NULL; EACH PUSH(all, n, room, ((Point){ i * 0.5, i * 0.25 })); printf("%zu %g\n", n, all[77].x); }
    else if (IS("ones")) { One **all = NULL; EACH { One *one = malloc(sizeof *one); one->value = i; PUSH(all, n, room, one); } printf("%zu %lld\n", n, (long long)all[77]->value); }
    else if (IS("objects")) { Three **all = NULL; EACH { Three *three = malloc(sizeof *three); *three = (Three){ i, i * 0.5, i * 0.25 }; PUSH(all, n, room, three); } printf("%zu %g\n", n, all[77]->x); }
    else if (IS("flags")) { Flags **all = NULL; EACH { Flags *flags = malloc(sizeof *flags); bool a = i % 2 == 0; *flags = (Flags){ a, !a, a, !a }; PUSH(all, n, room, flags); } printf("%zu %d\n", n, all[77]->b); }
    else if (IS("chain")) { Link *head = NULL; EACH { Link *link = malloc(sizeof *link); *link = (Link){ i, head }; head = link; } printf("%lld\n", (long long)head->value); }
    else if (IS("tree")) { Tree *top = build(19); printf("%d\n", top->left != NULL); }
    else if (IS("records")) { Item **all = NULL; EACH { Item *item = malloc(sizeof *item); *item = (Item){ "lily", i * 0.5, i }; PUSH(all, n, room, item); } printf("%zu %lld\n", n, (long long)all[77]->count); }
    else if (IS("enums")) { Shape **all = NULL; EACH { Shape *shape = malloc(sizeof *shape); *shape = (Shape){ (int)(i % 2), i * 0.5, 2 }; PUSH(all, n, room, shape); } printf("%zu\n", n); }
    else if (IS("texts")) { char **all = NULL; EACH { snprintf(text, sizeof text, "item %lld", (long long)i); PUSH(all, n, room, strdup(text)); } printf("%zu %s\n", n, all[77]); }
    else if (IS("long-texts")) { char **all = NULL; EACH { snprintf(text, sizeof text, "a text of about a hundred characters, as a line of a log or of a page has, with a number at its end %lld", (long long)i); PUSH(all, n, room, strdup(text)); } printf("%zu %zu\n", n, strlen(all[77])); }
    else if (IS("lists")) { List *all = NULL; EACH { List list = { malloc(3 * 8), 3, 3 }; for (int k = 0; k < 3; k++) list.items[k] = i + k; PUSH(all, n, room, list); } printf("%zu %lld\n", n, (long long)all[77].items[1]); }
    else if (IS("empty-lists")) { List *all = NULL; EACH PUSH(all, n, room, ((List){ NULL, 0, 0 })); printf("%zu %d\n", n, all[77].count); }
    else if (IS("closures")) { Closure **all = NULL; EACH { Closure *closure = malloc(sizeof *closure); *closure = (Closure){ add, i }; PUSH(all, n, room, closure); } printf("%zu %lld\n", n, (long long)all[77]->run(all[77], 1)); }
    else if (IS("map-int")) { IntTable all = int_table(16, true); EACH int_put(&all, i * 7, i); printf("%zu\n", all.count); }
    else if (IS("set-int")) { IntTable all = int_table(16, false); EACH int_put(&all, i * 7, 0); printf("%zu\n", all.count); }
    else if (IS("map-text")) { TextTable all = { calloc(16, 8), malloc(16 * 8), 0, 16 }; EACH { snprintf(text, sizeof text, "key %lld", (long long)i); text_put(&all, strdup(text), i); } printf("%zu\n", all.count); }
    else if (IS("deque")) { int64_t *all = NULL; EACH PUSH(all, n, room, i); printf("%zu %lld\n", n, (long long)all[0]); }
    else if (IS("queue")) { Queued *all = NULL; EACH { PUSH(all, n, room, ((Queued){ (double)(i % 1000), i })); for (size_t at = n - 1; at > 0 && all[(at - 1) / 2].priority > all[at].priority; at = (at - 1) / 2) { Queued up = all[(at - 1) / 2]; all[(at - 1) / 2] = all[at]; all[at] = up; } } printf("%zu %lld\n", n, (long long)all[0].item); }
    else puts("0");
    return 0;
}
