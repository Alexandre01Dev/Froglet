#ifndef NOTES_H
#define NOTES_H
/** A file of notes. */
typedef struct Notes Notes;
/** Opens the notes kept in `path`, or in memory for ":memory:". */
Notes *notes_open(const char *path);
void notes_close(Notes *notes);
/** Adds a note, and gives its number. */
long notes_add(Notes *notes, const char *text);
/** How many notes there are. */
int notes_count(const Notes *notes);
/** Calls `each` with every note. */
void notes_each(const Notes *notes, void (*each)(void *user, long number, const char *text), void *user);
#endif
