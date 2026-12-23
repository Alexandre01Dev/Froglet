#include "late.h"
#include <pthread.h>
struct Asked { void (*each)(void *user, int n); void *user; };
static void *body(void *asked) { ((struct Asked *)asked)->each(((struct Asked *)asked)->user, 7); return 0; }
void elsewhere(void (*each)(void *user, int n), void *user) {
    struct Asked asked = { each, user };
    pthread_t thread;
    pthread_create(&thread, 0, body, &asked);
    pthread_join(thread, 0);
}
