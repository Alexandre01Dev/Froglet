#ifndef THING_H
#define THING_H
#include <stddef.h>
#include <stdint.h>
/* What C keeps, in ways that a body shows less plainly. The names here are not those of thing.c, as in many a library. */
typedef struct Item { const char *name; int price; } Item;
void add_item(const Item *thing);
void add_words(const char *const *all, int count);
void later(void (*tell)(int number, void *user), void *user);
void tell_all(int number);
void label_is(const char *letter, const char *label);
void title_is(const char *);
void swap_title(const char *other);
void push(const char *label, int cost);
void best_of(const Item *items, int count);
void bytes_are(const char *text);
void curve_is(const double *numbers, int count);
double curve_sum(void);
void slot_is(int place, const char *it);
void note(const char *text);
/** Everything that was kept, in one line. */
const char *kept(void);
/** Uses the memory that was freed, if any was. */
void stir(void);

/* Numbers beside a text that are not its length. */
typedef struct Track { const char *title; int length; } Track;
Track track(int at);
typedef struct FileInfo { const char *name; size_t size; } FileInfo;
FileInfo file_info(void);
typedef struct Word { const char *word; int count; } Word;
Word most_used(void);
const char *song_title(int at, int *length);
void each_file(void (*tell)(const char *name, size_t size, void *user), void *user);
void play(const char *title, int length);
/* And one that is, of a text that does not end with a zero. */
typedef struct Part { const char *text; size_t length; } Part;
Part part(void);

/* Texts that stay C's, in a file that frees others. */
char *thing_describe(int at);
char *thing_name(int at);
char *thing_colour(int at);
char *thing_copy(const char *text);
void thing_free(char *text);

/* C frees what it is given. */
int eat(char *what);
int eat_const(const char *what);
double eat_numbers(const double *values, int count);
void owner_is(const char *who);
const char *owner(void);

/* Bits, constants and tables. */
typedef struct Flags { unsigned mode : 3; int level : 4; _Bool lit : 1; } Flags;
int flags_sum(Flags flags);
typedef struct Fixed { const int pair[2]; const char *const name; const int one; } Fixed;
int fixed_sum(Fixed fixed);
double trace(const double *m, int size);
typedef struct Wide { _Alignas(16) float x; float y; float z; float w; } Wide;
int are_aligned(const Wide *wides, int count);

/* Names of the C that frog writes. */
typedef enum { closed, open_now } status;
status state(int value);
int result(int call);
int call(const char *args);
int given(void (*back)(int));

/* Names that say something else. */
typedef struct Pool Pool;
Pool *pool_create(int room);
int pool_free(Pool *pool);
void pool_take(Pool *pool);
void pool_destroy(Pool *pool);
int add_all(int (*each)(int), int n);

/* Left out, with the reason. */
void histogram(const unsigned char *data, size_t n, int *out);
void swap(int *it, int i, int j);
int sum_range(const int *from, const int *to);
void drain(int *values, int count);
void item_consume(Item *thing);
void multiply(const double *a, const double *b, double *c, int n);
char *first_word(char *line);
#endif
