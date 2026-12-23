#ifndef LATE_H
#define LATE_H
/** Calls `each` on another thread, and waits for it. */
void elsewhere(void (*each)(void *user, int n), void *user);
#endif
