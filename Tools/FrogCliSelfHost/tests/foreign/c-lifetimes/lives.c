#include "lives_note.h"
#include <ctype.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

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

struct Reader { const char *text; char *room; };
Reader *reader_new(const char *text) {
    Reader *made = malloc(sizeof *made);
    if (!made) return NULL;
    made->text = text;
    made->room = malloc(16);
    if (!made->room) {
        free(made);
        return NULL;
    }
    return made;
}
int reader_open(const char *text, Reader **out) {
    Reader *made = calloc(1, sizeof *made);
    if (!made) goto failed;
    made->text = text;
    made->room = malloc(16);
    if (!made->room) goto failed;
    *out = made;
    return 0;
failed:
    free(made);
    return -1;
}
const char *reader_text(const Reader *reader) { return reader->text; }
void reader_free(Reader *reader) {
    if (reader) free(reader->room);
    free(reader);
}

typedef struct Item { const char *name; char *note; } Item;
static Item items[64];
static int item_count;
static void item_init(Item *item, const char *name) { item->name = name; item->note = malloc(8); }
static void item_free(Item *item) { free(item->note); }
static void items_insert_end(const Item *item) { items[item_count++] = *item; }
int item_add(const char *name) {
    Item item;
    item_init(&item, name);
    if (item.note == NULL) {
        item_free(&item);
        return -1;
    }
    items_insert_end(&item);
    return item_count;
}
const char *item_name(int at) { return items[at].name; }

typedef struct Word { const char *start; int length; } Word;
typedef struct Words { Word *all; int count, room; } Words;
static Word table[64];
static int table_count;
static void words_add(Words *words, const char *start, int length) {
    words->all[words->count].start = start;
    words->all[words->count++].length = length;
}
int word_add(const char *text) {
    Words words = { table, table_count, 64 };
    words_add(&words, text, (int)strlen(text));
    return table_count = words.count;
}
int word_add_here(const char *text) {
    Words words = { table, table_count, 64 };
    words.all[words.count++].start = text;
    return table_count = words.count;
}
/* In a block that is freed, whose field leads to the table. */
typedef struct Adder { Word *all; int count; const char *next; } Adder;
static void adder_store(Adder *adder) { adder->all[adder->count++].start = adder->next; }
int word_add_by(const char *text) {
    Adder *adder = malloc(sizeof *adder);
    if (!adder) return -1;
    adder->all = table;
    adder->count = table_count;
    adder->next = text;
    adder_store(adder);
    table_count = adder->count;
    free(adder);
    return table_count;
}
const char *word_at(int at) { return table[at].start; }
static void words_grow(Words *words, const char *start, int length) {
    if (words->count == words->room) {
        words->room = words->room ? words->room * 2 : 8;
        words->all = realloc(words->all, words->room * sizeof *words->all);
    }
    words_add(words, start, length);
}
int words_of(const char *text) {
    Words words = { NULL, 0, 0 };
    while (*text) {
        const char *start = text;
        while (*text && *text != ' ') text++;
        words_grow(&words, start, (int)(text - start));
        while (*text == ' ') text++;
    }
    int count = words.count;
    free(words.all);
    return count;
}

typedef struct Task { const char *said; struct Task *next; } Task;
static Task *first_task;
static void task_link(Task *task) { task->next = first_task; first_task = task; }
int task_add(const char *task_name) {
    int code = -1;
    Task *task = malloc(sizeof *task);
    if (!task) return -1;
    task->said = task_name;
    if (task_name[0] == '!') goto out;
    task_link(task);
    task = NULL;
    code = 0;
out:
    free(task);
    return code;
}
struct few { const char **items; int count; };
static const char **live, **loaded;
static int commit(struct few *few) { live = few->items; return 0; }
int once(const char *task_name) {
    struct few few = {0};
    few.items = malloc(4 * sizeof *few.items);
    few.items[0] = task_name;
    do {
        if (commit(&few) == 0) break;
        free(few.items);
    } while (0);
    return 0;
}
/* A count of who holds it: the last to let go frees it. */
typedef struct Leaf { int refs; const char *said; struct Leaf *next; } Leaf;
static Leaf *leaves;
static void leaf_link(Leaf *leaf) { leaf->refs++; leaf->next = leaves; leaves = leaf; }
static void leaf_release(Leaf *leaf) { if (leaf && --leaf->refs == 0) free(leaf); }
void leaf_add(const char *leaf_name) {
    Leaf *leaf = calloc(1, sizeof *leaf);
    if (!leaf) return;
    leaf->refs = 1;
    leaf->said = leaf_name;
    leaf_link(leaf);
    leaf_release(leaf);
}
int table_load(const char *name) {
    struct few all = {0};
    int code = -1;
    all.items = calloc(16, sizeof(char *));
    if (!all.items) goto done;
    all.items[0] = name;
    loaded = all.items;
    all.items = NULL;
    code = 0;
done:
    free(all.items);
    return code;
}
const char *kept_at(int at) {
    return at == 0 ? first_task->said : at == 1 ? live[0] : at == 2 ? leaves->said : loaded[0];
}
struct Names { const char **items; int count, room; };
static void names_grow(Names *names) {
    int room = names->room ? names->room * 2 : 1;
    const char **items = malloc(room * sizeof *items);
    for (int i = 0; i < names->count; i++) items[i] = names->items[i];
    free(names->items);
    names->items = items;
    names->room = room;
}
static void names_push(Names *names, const char *text) {
    if (names->count == names->room) names_grow(names);
    names->items[names->count++] = text;
}
Names *names_grown(const char *first, const char *second) {
    Names names = {0};
    names_push(&names, first);
    names_push(&names, second);
    Names *made = malloc(sizeof *made);
    *made = names;
    return made;
}
const char *names_at(const Names *names, int at) { return names->items[at]; }

typedef struct State { int *next; int left; } State;
typedef struct Stream { int *next; int left; State *state; void *(*take)(size_t); void (*zfree)(void *, void *); } Stream;
static void give_back(void *user, void *block) { (void)user; free(block); }
static void state_feed(State *state, int *next, int left) { state->next = next; state->left = left; }
static int stream_start(Stream *stream) {
    if (!stream->zfree) stream->zfree = give_back;
    stream->state = malloc(sizeof(State));
    return stream->state != NULL;
}
static int stream_run(Stream *stream) {
    int sum = 0;
    state_feed(stream->state, stream->next, stream->left);
    while (stream->state->left--) sum += *stream->state->next++;
    return sum;
}
static int stream_end(Stream *stream) {
    if (stream->state) {
        stream->zfree(NULL, stream->state);
        stream->state = NULL;
    }
    return 0;
}
int packed_sum(int *values, int count) {
    Stream stream;
    memset(&stream, 0, sizeof stream);
    stream.next = values;
    stream.left = count;
    if (!stream_start(&stream)) return -1;
    int sum = stream_run(&stream);
    stream_end(&stream);
    return sum;
}

int upper_count(const char *text, int mode) {
    char *copy = (char *)text;
    int count = 0;
    if (mode) copy = strdup(text);
    for (char *at = copy; *at; at++) count += isupper((unsigned char)*at) != 0;
    if (mode) free(copy);
    return count;
}

char *text_upper(const char *text) {
    char *made = strdup(text);
    for (char *at = made; *at; at++) *at = (char)toupper((unsigned char)*at);
    return made;
}
void text_free(char *text) { free(text); }
static void *ring_take(size_t size) {
    static char ring[4096];
    static size_t at;
    if (at + size > sizeof ring) at = 0;
    void *place = ring + at;
    at += size;
    return place;
}
char *text_temp(const char *text) {
    char *place = ring_take(strlen(text) + 1);
    strcpy(place, text);
    return place;
}
static char *known[64];
static int known_count;
char *text_same(const char *text) {
    char *found = NULL;
    for (int i = 0; i < known_count; i++)
        if (!strcmp(known[i], text)) found = known[i];
    if (!found) {
        found = strdup(text);
        known[known_count++] = found;
    }
    return found;
}
static struct { char *label; } last;
char *text_label(int number) {
    char *made = malloc(24);
    snprintf(made, 24, "<%d>", number);
    free(last.label);
    last.label = made;
    return made;
}
static int home_of(char **out) {
    static char *home;
    if (!home) home = strdup("/home/ada");
    *out = home;
    return 0;
}
char *text_home(void) {
    char *home;
    if (home_of(&home)) return NULL;
    return home;
}

Note *note_new(const char *title, const char *body, const char *tag) {
    Note *made = malloc(sizeof *made);
    made->title = (char *)title;
    made->body = (char *)body;
    made->tag = (char *)tag;
    return made;
}
const char *note_title(const Note *note) { return note->title; }

struct Pool { size_t size, used; };
Pool *pool_init(void *memory, size_t size) {
    Pool *pool = (Pool *)memory;
    pool->size = size;
    pool->used = sizeof *pool;
    return pool;
}
int pool_left(const Pool *pool) { return (int)(pool->size - pool->used); }
typedef struct Header { size_t length, room; } Header;
int vec_length(const int *vec) { return vec ? (int)((const Header *)(vec) - 1)->length : 0; }
