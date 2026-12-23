#ifndef BAG_H
#define BAG_H
#include <stddef.h>
/** A bag of words, written in C++. */
typedef struct Bag Bag;
Bag *bag_new(void);
void bag_free(Bag *bag);
/** Adds the words of `text`, and gives how many. */
size_t bag_add(Bag *bag, const char *text);
/** The word at `index`, which the bag keeps. */
const char *bag_at(const Bag *bag, size_t index);
size_t bag_size(const Bag *bag);
void bag_each(const Bag *bag, void (*each)(void *user, const char *word), void *user);
int throw_number(int number);
int throw_own(void);
#endif
