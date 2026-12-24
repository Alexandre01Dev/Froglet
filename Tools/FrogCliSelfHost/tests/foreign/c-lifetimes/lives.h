/* What stays after a call, what C gives, and what it frees: what a body does on its way out, or through others, decides. */
#ifndef LIVES_H
#define LIVES_H
#include <stddef.h>
void stir(void);

/* A text stays when the function gives up only when something fails. */
typedef struct Reader Reader;
Reader *reader_new(const char *text);
int reader_open(const char *text, Reader **out);
const char *reader_text(const Reader *reader);
void reader_free(Reader *reader);
int item_add(const char *name);
const char *item_name(int at);
/* Put behind a field of a variable of the body: behind it is a table that stays. */
int word_add(const char *text);
int word_add_here(const char *text);
int word_add_by(const char *text);
const char *word_at(int at);
/* The same, but what is behind the field is freed before the end. */
int words_of(const char *text);
/* What a state that is let go kept of the values is gone with it, as in miniz: neither is copied. */
int packed_sum(int *values, int count);

/* It frees a copy when it made one, never what it was given. */
int upper_count(char *text, int isCopied);

/* What C gives and keeps, beside a function that frees texts. */
char *text_upper(const char *text);
void text_free(char *text);
char *text_temp(const char *text);
char *text_same(const char *text);
char *text_label(int number);
char *text_home(void);

/* What C frees of what it is given, by another function, by another name, or in another file. */
typedef struct Note Note;
Note *note_new(const char *title, const char *body, const char *tag);
const char *note_title(const Note *note);
void note_free(Note *note);

/* A state in the memory that it is given. */
typedef struct Pool Pool;
Pool *pool_init(void *memory, size_t size);
int pool_left(const Pool *pool);
/* Before the first value is how many there are. */
int vec_length(const int *vec);
#endif
