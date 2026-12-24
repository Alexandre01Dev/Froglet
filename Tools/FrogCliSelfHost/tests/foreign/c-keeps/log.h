#ifndef LOG_H
#define LOG_H
#include <stddef.h>
/** C keeps what it is given, in all the ways that it can. Nothing here says so but the bodies of log.c. */
void log_prefix_is(const char *prefix);
const char *log_prefix(void);
typedef struct Item { const char *name; int price; } Item;
/** Copies the struct, not the text it leads to. */
void shop(const Item *item);
void shop_by_value(Item item);
const char *shop_name(int at);
/** Keeps the array. */
void plot(const double *values, int n);
double plot_sum(void);
/** Keeps an array and its texts. */
void choices(const char *const *words, int count);
const char *choice(int at);
/** Keeps the struct itself. */
typedef struct Options { const char *title; int size; } Options;
void options_are(const Options *options);
const char *options_title(void);
int options_size(void);
/** Keeps a part of the text, through a variable and another function. */
void after_colon(const char *text);
const char *rest(void);
/** Keeps nothing: a copy, and a length. */
void remember(const char *text);
const char *remembered(void);
/** Keeps the function, though its name does not say it. */
void each_time(void (*tell)(int number, void *user), void *user);
void tell(int number);
/** Uses the memory that was freed, if any was. */
void stir(void);
/** Keeps room that it writes in later: left out. */
void set_buffer(float *samples, int count);
#endif
