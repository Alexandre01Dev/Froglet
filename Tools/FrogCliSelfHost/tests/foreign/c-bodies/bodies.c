#define _GNU_SOURCE
#define _DARWIN_C_SOURCE
#include "bodies.h"
#include <math.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>

char *own_greet(const char *name) {
    char *made = malloc(strlen(name) + 8);
    sprintf(made, "hello %s", name);
    return made;
}
void own_free(char *text) { free(text); }
char *own_error(int code) { return strerror(code); }
char *own_place(void) { return getenv("PATH"); }
char *own_ending(const char *path) { return strrchr(path, '.'); }
static char *names[] = { "zero", "one", "two" };
static char *name_of(int id) { return names[id]; }
char *own_pick(int id) {
    char *(*pick)(int) = name_of;
    return pick(id);
}
static int look_up(int id, char **out) {
    *out = names[id];
    return 1;
}
char *own_name(int id) {
    char *out = NULL;
    if (!look_up(id, &out)) return NULL;
    return out;
}

static const char *slots[9];
void keep_or(const char *text) { slots[0] = text ?: "none"; }
void keep_rest(const char *text) {
    char *end;
    if (strtod(text, &end) > 0) slots[1] = end;
}
void keep_found(const char *text) { slots[2] = strcasestr(text, "TITLE"); }
static int leave(void *slot, const char *value) {
    *(const char **)slot = value;
    return 1;
}
void keep_through(const char *text) { leave(&slots[3], text); }
typedef struct View {
    const char **places;
    int count;
} View;
static View view_of(void) {
    View view = { slots, 9 };
    return view;
}
void keep_field(const char *text) {
    View view = view_of();
    if (view.count > 4) view.places[4] = text;
}
#ifdef __clang__
#pragma clang diagnostic ignored "-Wdeprecated-non-prototype"
#endif
void keep_old(text, unused) const char *text; int unused; { slots[5] = text; (void)unused; }
void keep_last(const char *text) { slots[6] = ({ const char *same = text; same; }); }
void keep_wide(const char *text) {
#if UINTPTR_MAX > 0xffffffff
    slots[7] = text;
#else
    static char copy[64];
    strncpy(copy, text, 63);
    slots[7] = copy;
#endif
}
/* Functions that call themselves, with what they are given and with a struct that holds it. */
typedef struct Holder {
    const char *text;
    struct Holder *next;
} Holder;
static void put_deep(Holder *holder, const char *text, int depth) {
    if (depth > 0) put_deep(holder, text, depth - 1);
    else holder->text = text;
}
static void show_deep(const Holder *holder, int depth) {
    Holder last = { holder->text, NULL };
    if (depth > 0) show_deep(&last, depth - 1);
    else slots[8] = last.text;
}
void keep_deep(const char *text, int depth) {
    Holder holder = { NULL, NULL };
    put_deep(&holder, text, depth);
    show_deep(&holder, depth);
}
static _Atomic(const double *) playing;
static atomic_int playing_count;
void keep_atomic(const double *values, int count) {
    atomic_store(&playing, values);
    atomic_store(&playing_count, count);
}
const char *kept(int at) { return slots[at]; }
double kept_sum(void) {
    const double *values = atomic_load(&playing);
    double sum = 0;
    for (int i = 0; i < playing_count; i++) sum += values[i];
    return sum;
}
/* Writes in the memory that was let go, so that what was only lent is seen to be gone. */
void stir(void) {
    for (int size = 8; size < 512; size += 8) {
        void *blocks[40];
        for (int i = 0; i < 40; i++) {
            blocks[i] = malloc(size);
            memset(blocks[i], 'Z', size);
            ((char *)blocks[i])[size - 1] = 0;
        }
        for (int i = 0; i < 40; i++) free(blocks[i]);
    }
}

double path_length(const float *points, int count) {
    double sum = 0;
    for (int i = 1; i < count; i++) sum += hypot(points[2 * i] - points[2 * i - 2], points[2 * i + 1] - points[2 * i - 1]);
    return sum;
}
double diagonal(const double *m, int n) {
    double product = 1;
    for (int i = 0; i < n; i++) product *= m[i * (n + 1)];
    return product;
}
int bits_set(const uint8_t *bitmap, int num_bits) {
    int set = 0;
    for (int i = 0; i < num_bits; i++) set += bitmap[i / 8] >> (i % 8) & 1;
    return set;
}
long sum_bytes(const int16_t *samples, size_t size) {
    long sum = 0;
    for (size_t i = 0; i < size / sizeof(int16_t); i++) sum += samples[i];
    return sum;
}
double grid_sum(const double *cells, int cell_size, int cells_x, int cells_y) {
    double sum = 0;
    for (int i = 0; i < cells_x * cells_y; i++) sum += cells[i] * cell_size;
    return sum;
}
int second_row(const uint8_t *pixels, int height, int stride_in_bytes) { return height < 2 ? -1 : pixels[stride_in_bytes]; }
int pack(const char *src, char *dest, int srcSize, int destSize) {
    int made = 0;
    for (int i = 0; i < srcSize && made < destSize; i++)
        if (src[i] != 'x') dest[made++] = src[i];
    return made;
}
void fib(int n, long *out) {
    long a = 0, b = 1;
    for (int i = 0; i < n; i++) {
        long next = a + b;
        a = b;
        b = next;
    }
    *out = a;
}

typedef struct Reader {
    const char *path;
    void *self;
    int size;
} Reader;
static int reader_open(Reader *reader, const char *path) {
    memset(reader, 0, sizeof *reader);
    reader->self = reader;
    reader->path = path;
    reader->size = (int)strlen(path);
    return 1;
}
static int reader_size(Reader *reader, int *size) {
    *size = reader->size;
    return 1;
}
static void reader_close(Reader *reader) { free(NULL); (void)reader; }
int text_size(const char *path, int *size) {
    Reader reader;
    if (!reader_open(&reader, path)) return 0;
    int done = reader_size(&reader, size);
    reader_close(&reader);
    return done;
}
typedef struct Stream {
    const uint8_t *in;
    size_t left;
    uint8_t *out;
    size_t room;
    struct State *state;
} Stream;
struct State {
    Stream *owner;
};
static int stream_init(Stream *stream) {
    stream->state = calloc(1, sizeof *stream->state);
    if (!stream->state) return -1;
    stream->state->owner = stream;
    return 0;
}
static int stream_run(Stream *stream) {
    int done = 0;
    while (stream->left && stream->room) {
        *stream->out++ = *stream->in++;
        stream->left--;
        stream->room--;
        done++;
    }
    return done;
}
static void stream_end(Stream *stream) { free(stream->state); }
int squeeze(uint8_t *dest, size_t dest_size, const uint8_t *src, size_t src_size) {
    Stream stream = { 0 };
    if (stream_init(&stream)) return -1;
    stream.in = src;
    stream.left = src_size;
    stream.out = dest;
    stream.room = dest_size;
    int done = stream_run(&stream);
    stream_end(&stream);
    return done;
}
typedef struct Sum {
    const uint8_t *at;
    size_t left;
    uint32_t *table;
} Sum;
static void sum_init(Sum *sum) {
    sum->table = malloc(256 * sizeof *sum->table);
    for (int i = 0; i < 256; i++) sum->table[i] = i * 3;
}
static void sum_end(Sum *sum) { free(sum->table); }
uint32_t checksum(const uint8_t *data, size_t size) {
    Sum sum;
    uint32_t total = 0;
    sum_init(&sum);
    sum.at = data;
    sum.left = size;
    while (sum.left--) total += sum.table[*sum.at++];
    sum_end(&sum);
    return total;
}
long megabytes(void) {
    struct rusage usage;
    getrusage(RUSAGE_SELF, &usage);
#ifdef __APPLE__
    return usage.ru_maxrss / (1024 * 1024);
#else
    return usage.ru_maxrss / 1024;
#endif
}

static Style style_kept;
void set_style(const Style *style) { style_kept = *style; }
const char *style_name(void) { return style_kept.name; }
struct Node {
    char *name;
    struct Node *next;
};
static struct Node *head;
void node_add(const char *name) {
    struct Node *made = malloc(sizeof *made);
    while (head) {
        struct Node *next = head->next;
        free(head->name);
        free(head);
        head = next;
    }
    made->name = strdup(name);
    made->next = NULL;
    head = made;
}

static void box_free(void *block) { if (block) free((size_t *)block - 2); }
void eat_boxed(char *text) { box_free(text); }
int length_before(const char *text) { return text[-1]; }

/* As lz4 does: the state is a variable of count_runs, which others know by other names. */
struct inner { const uint8_t *spots[4]; const uint8_t *from; int found; };
typedef union { char room[256]; struct inner inner; } State;

static State *state_init(void *memory, size_t size) {
    if (memory == NULL || size < sizeof(State)) return NULL;
    memset(memory, 0, sizeof(State));
    return (State *)memory;
}
static void put_place(const uint8_t *place, int at, void *table) {
    const uint8_t **spots = (const uint8_t **)table;
    spots[at] = place;
}
static int runs_with(void *memory, const uint8_t *data, int size) {
    struct inner *const state = &state_init(memory, sizeof(State))->inner;
    const uint8_t *base = data - state->found;
    state->from = data;
    for (int i = 1; i < size; i++) {
        put_place(base + i, i & 3, state->spots);
        if (data[i] < data[i - 1]) state->found++;
    }
    return state->found + 1;
}
int count_runs(const uint8_t *data, int size) {
    State state;
    State *const it = &state;
    return size > 0 ? runs_with(it, data, size) : 0;
}

/* As miniz does. */
static void marks_open(struct inner *state, const uint8_t *data) { state->from = data; state->found = 0; }
int count_marks(const uint8_t *data, int size) {
    struct inner *state = (struct inner *)malloc(sizeof(struct inner));
    int found;
    if (!state) return -1;
    marks_open(state, data);
    for (int i = 0; i < size; i++) state->found += state->from[i] == 7;
    found = state->found;
    free(state);
    return found;
}

struct link { struct link *next; };
struct linked_text { const char *text; struct link link; };
static struct link *links;
static void link_push(struct link *link) { link->next = links; links = link; }
int keep_linked(const char *text) {
    struct linked_text *item = malloc(sizeof *item);
    if (!item) return 0;
    item->text = text;
    if (!text[0]) { free(item); return 0; }
    link_push(&item->link);
    return 1;
}
const char *linked(void) { return links ? ((struct linked_text *)((char *)links - offsetof(struct linked_text, link)))->text : NULL; }
