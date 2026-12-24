/* The shapes of work.flet in C: malloc and free, every free written by hand. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct Tree { struct Tree *left, *right; } Tree;
typedef struct Link { long value; struct Link *next; } Link;
typedef struct Row { long id, size; } Row;
typedef struct Child { struct Child *parent, *left, *right; } Child;
typedef struct Both { long value; struct Both *before, *after; } Both;
typedef struct Rows { Row **items; size_t count, capacity; } Rows;

static void add(Rows *rows, Row *row) {
    if (rows->count == rows->capacity)
        rows->items = realloc(rows->items, (rows->capacity = rows->capacity ? rows->capacity * 2 : 4) * sizeof *rows->items);
    rows->items[rows->count++] = row;
}
static Row *new_row(long id, long size) { Row *row = malloc(sizeof *row); *row = (Row){ id, size }; return row; }
static Tree *build(int depth) {
    Tree *tree = malloc(sizeof *tree);
    *tree = depth == 0 ? (Tree){ 0, 0 } : (Tree){ build(depth - 1), build(depth - 1) };
    return tree;
}
static long count(const Tree *tree) { return tree == NULL ? 0 : 1 + count(tree->left) + count(tree->right); }
static void drop_tree(Tree *tree) { if (tree != NULL) { drop_tree(tree->left); drop_tree(tree->right); free(tree); } }
static Link *links(long length) {
    Link *head = NULL;
    for (long i = 0; i < length; i++) { Link *link = malloc(sizeof *link); *link = (Link){ i, head }; head = link; }
    return head;
}
static long total(const Link *head) { long sum = 0; for (; head != NULL; head = head->next) sum += head->value; return sum; }
static void drop_links(Link *head) { while (head != NULL) { Link *next = head->next; free(head); head = next; } }
static Child *grow(Child *parent, int depth) {
    Child *made = malloc(sizeof *made);
    *made = (Child){ parent, 0, 0 };
    if (depth > 0) { made->left = grow(made, depth - 1); made->right = grow(made, depth - 1); }
    return made;
}
static void drop_child(Child *child) { if (child != NULL) { drop_child(child->left); drop_child(child->right); free(child); } }

static long tree(void) { long sum = 0; for (int k = 0; k < 32; k++) { Tree *top = build(14); sum += count(top); drop_tree(top); } return sum; }
static long chain(void) { long sum = 0; for (int k = 0; k < 100; k++) { Link *head = links(10000); sum += total(head) % 1000; drop_links(head); } return sum; }
static long walk(void) { Link *head = links(1000); long sum = 0; for (int k = 0; k < 1000; k++) { sum += total(head) % 1000; __asm__ volatile("" ::: "memory"); } drop_links(head); return sum; }
static long objects(void) {
    long sum = 0;
    for (long k = 0; k < 1000; k++) {
        Rows rows = { 0 };
        for (long i = 0; i < 1000; i++) add(&rows, new_row(i, k));
        for (size_t i = 0; i < rows.count; i++) sum += rows.items[i]->id + rows.items[i]->size;
        for (size_t i = 0; i < rows.count; i++) free(rows.items[i]);
        free(rows.items);
    }
    return sum;
}
static long shared(void) {
    Rows rows = { 0 };
    for (long i = 0; i < 1000; i++) add(&rows, new_row(i, 1));
    long sum = 0;
    for (long k = 0; k < 1000; k++) {
        Rows picked = { 0 };
        for (size_t i = 0; i < rows.count; i++) add(&picked, rows.items[i]);
        sum += picked.items[k]->id;
        free(picked.items);
    }
    for (size_t i = 0; i < rows.count; i++) free(rows.items[i]);
    free(rows.items);
    return sum;
}
/* Open addressing, a power of two, at most three quarters full. */
typedef struct Map { long *keys; Row **rows; size_t count, capacity; } Map;
static size_t place(const Map *map, long key) {
    size_t at = (size_t)((unsigned long)key * 0x9E3779B97F4A7C15ul >> 20) & (map->capacity - 1);
    while (map->rows[at] != NULL && map->keys[at] != key) at = (at + 1) & (map->capacity - 1);
    return at;
}
static void put(Map *map, long key, Row *row) {
    if ((map->count + 1) * 4 > map->capacity * 3) {
        Map wider = { 0, 0, map->count, map->capacity ? map->capacity * 2 : 8 };
        wider.keys = malloc(wider.capacity * sizeof *wider.keys);
        wider.rows = calloc(wider.capacity, sizeof *wider.rows);
        for (size_t i = 0; i < map->capacity; i++)
            if (map->rows[i] != NULL) { size_t at = place(&wider, map->keys[i]); wider.keys[at] = map->keys[i]; wider.rows[at] = map->rows[i]; }
        free(map->keys);
        free(map->rows);
        *map = wider;
    }
    size_t at = place(map, key);
    if (map->rows[at] == NULL) map->count++; else free(map->rows[at]);
    map->keys[at] = key;
    map->rows[at] = row;
}
static long map(void) {
    long sum = 0;
    for (long k = 0; k < 100; k++) {
        Map rows = { 0 };
        for (long i = 0; i < 10000; i++) put(&rows, i * 7, new_row(i, k));
        for (long i = 0; i < 10000; i++) sum += rows.rows[place(&rows, i * 7)]->size;
        for (size_t i = 0; i < rows.capacity; i++) free(rows.rows[i]);
        free(rows.keys);
        free(rows.rows);
    }
    return sum;
}
static long parent(void) { long sum = 0; for (int k = 0; k < 32; k++) { Child *top = grow(NULL, 14); sum += top->left != NULL; drop_child(top); } return sum; }
static long ring(void) {
    long sum = 0;
    for (long k = 0; k < 10000; k++) {
        Both *first = malloc(sizeof *first), *last = first;
        *first = (Both){ k, 0, 0 };
        for (long i = 1; i < 100; i++) { Both *next = malloc(sizeof *next); *next = (Both){ i, last, 0 }; last->after = next; last = next; }
        first->before = last;
        sum += first->before->value;
        while (first != NULL) { Both *next = first->after; free(first); first = next; }
    }
    return sum;
}
static long texts(void) {
    long sum = 0;
    for (long k = 0; k < 1000; k++) {
        char **all = NULL;
        size_t capacity = 0;
        for (long i = 0; i < 1000; i++) {
            char text[32];
            if ((size_t)i == capacity) all = realloc(all, (capacity = capacity ? capacity * 2 : 4) * sizeof *all);
            snprintf(text, sizeof text, "item %ld", i + k);
            all[i] = strdup(text);
        }
        for (long i = 0; i < 1000; i++) sum += (long)strlen(all[i]);
        for (long i = 0; i < 1000; i++) free(all[i]);
        free(all);
    }
    return sum;
}
static long queue(void) {
    static Row *waiting[1024];
    size_t head = 0, count_now = 0;
    long sum = 0;
    for (long k = 0; k < 1000000; k++) {
        waiting[(head + count_now++) & 1023] = new_row(k, 1);
        if (count_now > 1000) { Row *row = waiting[head]; head = (head + 1) & 1023; count_now--; sum += row->size; free(row); }
    }
    for (; count_now > 0; count_now--, head = (head + 1) & 1023) free(waiting[head]);
    return sum;
}

int main(int count_of_arguments, char **arguments) {
    static const struct { const char *name; long (*run)(void); } shapes[] = {
        { "tree", tree }, { "chain", chain }, { "walk", walk }, { "objects", objects }, { "shared", shared }, { "map", map },
        { "parent", parent }, { "ring", ring }, { "texts", texts }, { "queue", queue },
    };
    long sum = 0;
    for (size_t i = 0; count_of_arguments > 1 && i < sizeof shapes / sizeof shapes[0]; i++)
        if (strcmp(arguments[1], shapes[i].name) == 0) sum = shapes[i].run();
    printf("%ld\n", sum);
}
