#ifndef VIEW_H
#define VIEW_H
#include <stddef.h>
#include <stdint.h>
/** Calls `each` with every part of `text`, none of which ends with a zero. */
void split(const char *text, char at, void (*each)(void *user, const char *data, size_t size), void *user);
/** A name, which ends with a zero, and a number that is not its length. */
void each_name(void (*each)(const char *name, int count, void *user), void *user);
void each_row(void (*each)(const int *cells, int count, const uint8_t *bytes, size_t length, void *user), void *user);
/** The first line, and how long it is. */
const char *first_line(size_t *length);
/** 32 bytes, which are no text. */
const uint8_t *key(void);
const uint8_t *key_bytes(size_t *size);
const double *measures(int *count);
typedef struct View { const char *data; size_t length; int color; } View;
View word(int at);
/** The header says that there always is one. */
const char *_Nonnull name_of(int k);
typedef struct Pond Pond;
Pond *_Nonnull pond_of(int k);
int pond_depth(const Pond *pond);
#endif
