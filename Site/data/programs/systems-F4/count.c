#include <pthread.h>
#include <stdio.h>

static int count = 0;

static void *bump(void *unused) {
    (void)unused;
    for (int i = 0; i < 200000; i++) count++;
    return NULL;
}

int main(void) {
    pthread_t threads[4];
    for (int t = 0; t < 4; t++) pthread_create(&threads[t], NULL, bump, NULL);
    for (int t = 0; t < 4; t++) pthread_join(threads[t], NULL);
    printf("%d of 800000\n", count);
    return 0;
}
