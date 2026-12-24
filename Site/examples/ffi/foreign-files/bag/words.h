/* What Froglet sees of words.cpp: a header in C, whose functions may give and take what C has. */
#ifndef WORDS_H
#define WORDS_H

/* A bag of words: only words.cpp knows what it is made of. */
typedef struct Bag Bag;

Bag *bag_new(void);
void bag_free(Bag *bag);

/* Adds a word; one longer than 12 bytes is refused. */
void bag_add(Bag *bag, const char *word);

/* How many times a word was added. */
int bag_count(const Bag *bag, const char *word);

/* The words in the order of the alphabet, separated by `between`. The text stays the bag's. */
const char *bag_join(Bag *bag, const char *between);

#endif
