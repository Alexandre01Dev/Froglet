#include <stdint.h>

/// How much the library club holds.
int64_t live_blocks(void);

/// Runs `body` on a thread of its own, and waits for its end.
void on_a_thread(void (*body)(void *), void *context);
