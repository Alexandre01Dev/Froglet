/* A library that starts workers, called from several threads: its own code runs in a thread of its own. */
#include "pixels.h"

#include <pthread.h>
#include <stdatomic.h>
#include <stdio.h>
#include <string.h>

static atomic_int wrong;

static void expect(int right) {
    if (!right) atomic_fetch_add(&wrong, 1);
}

/* Runs where the library was called, not in the library's own thread. */
static int32_t even(void *caller, const char *arguments, size_t length, pixels_string *result) {
    int64_t n;
    char answer;
    expect(length == sizeof n && pthread_equal(*(pthread_t *)caller, pthread_self()));
    memcpy(&n, arguments, sizeof n);
    answer = n % 2 == 0;
    return pixels_string_set(result, &answer, 1);
}

static void *work(void *given) {
    pixels_runtime *rt = NULL;
    pixels_List_Int *odd = NULL, *halves = NULL;
    pixels_Counter *counter = NULL;
    int64_t sum = 0;
    pthread_t self = pthread_self();
    const pixels_function is_even = {even, &self, NULL};
    expect(pixels_runtime_shared(&rt) == PIXELS_OK);
    for (int turn = 0; turn < 30; turn++) {
        expect(pixels_squares(rt, 300, &sum) == PIXELS_OK && sum == 9045050);
        expect(pixels_List_Int_new(rt, &odd) == PIXELS_OK);
        for (int64_t n = 0; n < 300; n++) expect(pixels_List_Int_add(rt, odd, n == 250 ? 251 : n * 2) == PIXELS_OK);
        expect(pixels_halves(rt, odd, &halves) == PIXELS_FAILED);
        expect(strcmp(pixels_error_code(rt), "ODD") == 0 && strcmp(pixels_error_message(rt), "251 has no half.") == 0);
        expect(pixels_told(rt, odd, &is_even, &sum) == PIXELS_OK && sum == 299);
        expect(pixels_Counter_new(rt, &counter) == PIXELS_OK);
        expect(pixels_Counter_add(rt, counter, odd, &sum) == PIXELS_OK);
        pixels_Counter_release(counter);
        pixels_List_Int_release(odd);
    }
    pixels_runtime_destroy(rt);
    return given;
}

int main(void) {
    pixels_runtime *rt = NULL;
    int64_t sum = 0;
    pthread_t threads[4];
    printf("started: %d\n", (int)pixels_runtime_shared(&rt));
    printf("squares: %d %lld\n", (int)pixels_squares(rt, 1000, &sum), (long long)sum);
    for (int k = 0; k < 4; k++) pthread_create(&threads[k], NULL, work, NULL);
    for (int k = 0; k < 4; k++) pthread_join(threads[k], NULL);
    printf("4 threads: %d wrong answers\n", atomic_load(&wrong));
    printf("squares again: %d %lld\n", (int)pixels_squares(rt, 1000, &sum), (long long)sum);
    pixels_runtime_destroy(rt);
    return 0;
}
