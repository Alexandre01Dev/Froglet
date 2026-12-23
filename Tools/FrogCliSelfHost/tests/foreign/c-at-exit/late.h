#ifndef LATE_H
#define LATE_H
/** Calls `f` when the program ends. */
void on_end(void (*f)(int code, void *user), void *user);
#endif
