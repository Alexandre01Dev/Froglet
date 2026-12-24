#ifndef BOX_H
#define BOX_H
/* For frog, which reads this header with __FROGLET__ defined; clang has this attribute since its version 21 only. */
#ifdef __FROGLET__
#define OWNER(release) __attribute__((malloc(release, 1)))
#else
#define OWNER(release)
#endif
typedef struct Box Box;
void box_free(Box *box);
/* The header says who lets it go: frog does it after the last use. */
Box *box_new(int size) OWNER(box_free);
/* It does not say so here: the program lets it go. */
Box *box_copy(const Box *box);
int box_size(const Box *box);
int boxes_alive(void);
/* Three texts: malloc's, a static one, and one the box keeps. Only the first is freed. */
char *made_text(int n);
char *static_text(int n);
char *box_label(Box *box);
#endif
