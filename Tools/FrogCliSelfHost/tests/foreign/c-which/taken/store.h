/* Its functions are in several files, of which some are not for a program. */
#ifndef STORE_H
#define STORE_H
int store_put(int value);
/* In store_disk.c, and again in test_store.c for the tests. */
int store_flush(void);
/* In store_time.c, and in store.c for another system only. */
int store_time(void);
/* In side.c, whose main is for its own tests. */
int store_side(int value);
#endif
