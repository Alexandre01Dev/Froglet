#include "thing.h"
#include "shelf.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct Job { void (*tell)(int, void *); void *user; } Job;
static Item items[8], pushed[8], best;
static const char *words_kept[8], *the_title, *swapped, *labels[4], *slots[4];
static const unsigned char *bytes;
static Job jobs[4];
static int item_count, word_count, job_count, push_count;
static char noted[64];

void add_item(const Item *item) { memcpy(&items[item_count++], item, sizeof *item); }
void add_words(const char *const *words, int count) {
    memcpy(words_kept, words, count * sizeof *words);
    word_count = count;
}
void later(void (*tell)(int number, void *user), void *user) {
    Job job = { tell, user };
    memcpy(&jobs[job_count++], &job, sizeof job);
}
void tell_all(int number) {
    for (int k = 0; k < job_count; k++)
        jobs[k].tell(number, jobs[k].user);
}
static const char **find(const char *key) { return key[0] == 'n' ? NULL : &labels[key[0] - 'a']; }
void label_is(const char *key, const char *value) {
    const char **slot = find(key);
    if (slot != NULL) *slot = value;
}
static void replace(const char **slot, const char *value) { *slot = value; }
void title_is(const char *title) { replace(&the_title, title); }
static void exchange(const char **a, const char **b) {
    const char *held = *a;
    *a = *b;
    *b = held;
}
void swap_title(const char *title) {
    const char *mine = title;
    exchange(&swapped, &mine);
}
static Item make_item(const char *name, int price) {
    Item item;
    item.name = name;
    item.price = price;
    return item;
}
void push(const char *name, int price) { pushed[push_count++] = make_item(name, price); }
static const Item *cheapest(const Item *all, int count) {
    const Item *least = all;
    for (int k = 1; k < count; k++)
        if (all[k].price < least->price)
            least = &all[k];
    return least;
}
static const Item *the_best;
void best_of(const Item *all, int count) { the_best = cheapest(all, count); }
static const unsigned char *bytes_of(const char *text) { return (const unsigned char *)text; }
void bytes_are(const char *text) { bytes = bytes_of(text); }
void curve_is(const double *values, int count) { store_curve(values, count); }
double curve_sum(void) { return stored_sum(); }
typedef const char **Slots;
void slot_is(int at, const char *text) {
    Slots all = slots;
    all[at] = text;
}
/* shelf.c has another function of this name, which does not copy. */
static void keep(const char *text) { snprintf(noted, sizeof noted, "%s", text); }
void note(const char *text) { keep(text); }
const char *kept(void) {
    static char line[1024];
    best = *the_best;
    snprintf(line, sizeof line, "%s %d | %s %s | %s | %s | %s | %s %d | %s %d | %c%c | %s | %s", items[0].name, items[0].price, words_kept[0], words_kept[word_count - 1],
        labels[0], the_title, swapped, pushed[0].name, pushed[0].price, best.name, best.price, bytes[0], bytes[1], slots[1], noted);
    return line;
}
void stir(void) {
    void *blocks[400];
    for (int k = 0; k < 400; k++) {
        blocks[k] = malloc(8 + k % 160);
        memset(blocks[k], '#', 8 + k % 160);
    }
    for (int k = 0; k < 400; k++)
        free(blocks[k]);
}

Track track(int at) { Track made = { at == 0 ? "Blue frog" : "Green frog", at == 0 ? 215 : 4 }; return made; }
FileInfo file_info(void) { FileInfo made = { "notes.txt", 1200 }; return made; }
Word most_used(void) { Word made = { "frog", 4000 }; return made; }
const char *song_title(int at, int *length) { *length = 215; return at == 0 ? "Blue frog" : "Green frog"; }
void each_file(void (*tell)(const char *name, size_t size, void *user), void *user) {
    tell("notes.txt", 1200, user);
    tell("a.c", 2, user);
}
static int played;
void play(const char *title, int length) { played = length; printf("%s, %d seconds\n", title, played); fflush(stdout); }
Part part(void) { static const char all[] = "one two three"; Part made = { all + 4, 3 }; return made; }

char *thing_describe(int at) {
    char *text = malloc(32);
    if (text == NULL)
        return NULL;
    snprintf(text, 32, "thing %d", at);
    return text;
}
static char *names[3] = { "one", "two", "three" };
static const char *const colours[2] = { "green", "blue" };
char *thing_name(int at) { return names[at % 3]; }
char *thing_colour(int at) {
    char *colour = (char *)colours[at % 2];
    return colour;
}
static char *copied(const char *text) { return strdup(text); }
char *thing_copy(const char *text) { return copied(text); }
void thing_free(char *text) { free(text); }

int eat(char *text) { int length = (int)strlen(text); free(text); return length; }
int eat_const(const char *text) { return eat((char *)text); }
double eat_numbers(const double *numbers, int count) {
    double sum = 0;
    for (int k = 0; k < count; k++)
        sum += numbers[k];
    free((void *)numbers);
    return sum;
}
static const char *the_owner;
void owner_is(const char *name) { free((void *)the_owner); the_owner = name; }
const char *owner(void) { return the_owner; }

int flags_sum(Flags flags) { return flags.mode * 100 + flags.level * 10 + flags.lit; }
int fixed_sum(Fixed fixed) { return fixed.pair[0] + fixed.pair[1] + fixed.one + (int)strlen(fixed.name); }
double trace(const double *matrix, int n) {
    double sum = 0;
    for (int i = 0; i < n; i++)
        sum += matrix[i * n + i];
    return sum;
}
int are_aligned(const Wide *wides, int count) { return (uintptr_t)wides % 16 == 0 && count > 0 && wides[count - 1].w == 4; }

status state(int value) { return value > 0 ? open_now : closed; }
int result(int number) { return number + 1; }
int call(const char *args) { return (int)strlen(args); }
int given(void (*back)(int)) { back(7); return 8; }

struct Pool { int room, used; };
Pool *pool_create(int room) {
    Pool *pool = calloc(1, sizeof *pool);
    pool->room = room;
    return pool;
}
int pool_free(Pool *pool) { return pool->room - pool->used; }
void pool_take(Pool *pool) { pool->used++; }
void pool_destroy(Pool *pool) { free(pool); }
int add_all(int (*each)(int), int n) {
    int sum = 0;
    for (int k = 0; k < n; k++)
        sum += each(k);
    return sum;
}

void histogram(const unsigned char *data, size_t n, int *bins) {
    for (size_t k = 0; k < n; k++)
        bins[data[k]]++;
}
void swap(int *a, int i, int j) { int held = a[i]; a[i] = a[j]; a[j] = held; }
int sum_range(const int *first, const int *last) {
    int sum = 0;
    while (first != last)
        sum += *first++;
    return sum;
}
void drain(int *numbers, int count) { numbers[count - 1] = 0; free(numbers); }
void item_consume(Item *item) { item->price = 0; free(item); }
void multiply(const double *a, const double *b, double *c, int n) {
    for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++) {
            c[i * n + j] = 0;
            for (int k = 0; k < n; k++)
                c[i * n + j] += a[i * n + k] * b[k * n + j];
        }
}
char *first_word(char *text) { return strtok(text, " "); }
