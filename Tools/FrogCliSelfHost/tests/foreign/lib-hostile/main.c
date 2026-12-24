#include "vault.h"

#include <inttypes.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static vault_runtime *runtime;

static void say(const char *what, vault_status status) {
    printf("%s: %d%s%s\n", what, (int)status, status == 0 ? "" : " ", status == 0 ? "" : vault_error_message(runtime));
}

/* What is not a runtime. */
static void runtimes(void) {
    int64_t out = 0, local = 0;
    printf("a runtime that is NULL: %d\n", (int)vault_count(NULL, &out));
    void *odd[] = { (void *)1, (void *)(intptr_t)-1, (void *)(uintptr_t)0x123456789, &local, (void *)&vault_count };
    for (size_t k = 0; k < sizeof odd / sizeof *odd; k++)
        printf("a runtime that is no runtime: %d\n", (int)vault_count((vault_runtime *)odd[k], &out));
    vault_Box *box = NULL;
    vault_Box_new(runtime, &box);
    printf("an object in its place: %d\n", (int)vault_count((vault_runtime *)(void *)box, &out));
    vault_runtime_destroy((vault_runtime *)(void *)box);
    printf("a runtime where an object goes: %d\n", (int)vault_Box_open(runtime, (vault_Box *)(void *)runtime, &out));
    printf("retained as an object: %s\n", vault_Box_retain((vault_Box *)(void *)runtime) == NULL ? "NULL" : "taken");
    vault_Box_release((vault_Box *)(void *)runtime);
    vault_runtime *second = NULL;
    printf("a second one: %d %s\n", (int)vault_runtime_create(&second), vault_error_code(second));
    vault_runtime_destroy(second);
    vault_runtime_destroy(second);
    printf("one destroyed: %d %s\n", (int)vault_count(second, &out), vault_error_code(second));
    vault_Box_release(box);
}

/* What is not an object, or is one no more. */
static void objects(void) {
    int64_t out = 0;
    say("NULL", vault_Box_open(runtime, NULL, &out));
    say("a made up one", vault_Box_open(runtime, (vault_Box *)(uintptr_t)0x7654321, &out));
    vault_Box *box = NULL;
    vault_Box_new(runtime, &box);
    vault_Safe *safe = NULL;
    vault_Safe_new(runtime, &safe);
    say("a Safe as a Box", vault_Box_open(runtime, vault_Safe_as_Box(safe), &out));
    say("a Box as a Safe", vault_Safe_get_code(runtime, (vault_Safe *)(void *)box, &out));
    vault_Box_release(box);
    say("one let go", vault_Box_open(runtime, box, &out));
    vault_Box_release(box);
    vault_Box_release(box);
    printf("retained once it is gone: %s\n", vault_Box_retain(box) == NULL ? "NULL" : "taken");
    /* Its place is given again: the old number is still none of the new one's. */
    vault_Box *others[3000];
    for (int k = 0; k < 3000; k++)
        vault_Box_new(runtime, &others[k]);
    vault_Box_release(box);
    say("the old one, after 3000 new", vault_Box_open(runtime, box, &out));
    int alive = 0;
    for (int k = 0; k < 3000; k++) {
        alive += vault_Box_open(runtime, others[k], &out) == VAULT_OK;
        vault_Box_release(others[k]);
    }
    printf("the new ones: %d alive\n", alive);
    vault_Safe_release(safe);
}

static void texts(void) {
    vault_string text;
    say("NULL with a length", vault_echo(runtime, NULL, 5, &text));
    say("not UTF-8", vault_echo(runtime, "\xff\xfe", 2, &text));
    say("a length of -1", vault_echo(runtime, "abc", (size_t)-1, &text));
    say("a text cut in a letter", vault_echo(runtime, "\xf0\x9f\x90", 3, &text));
    say("empty", vault_echo(runtime, NULL, 0, &text));
    printf("  %zu '%s'\n", text.length, text.utf8);
    vault_string_free(&text);
    vault_string_free(&text);
    vault_string_free(NULL);
    say("a NUL inside", vault_echo(runtime, "a\0b", 3, &text));
    printf("  %zu\n", text.length);
    vault_string_free(&text);
}

/* Bytes that are not what they should be. */
static unsigned char room[1 << 16];
static size_t used;
static void word(uint64_t value) { memcpy(room + used, &value, 8); used += 8; }
static void byte(unsigned char value) { room[used++] = value; }
static void text(const char *value) { word(strlen(value)); memcpy(room + used, value, strlen(value)); used += strlen(value); }
static void item(const char *name, uint64_t kind, uint64_t weight, uint64_t owner, uint64_t parts) {
    text(name); word(kind); word(weight); word(owner); word(parts);
}
static void sized(const char *what) {
    int64_t out = -1;
    vault_status status = vault_size_p(runtime, (const char *)room, used, &out);
    say(what, status);
    if (status == 0)
        printf("  %" PRId64 "\n", out);
    used = 0;
}

static void bytes(void) {
    int64_t out = 0;
    word(1); item("ruby", 1, 7, 0, 0); sized("one item");
    sized("nothing at all");
    word(0); sized("no item");
    word(1); sized("a count and nothing");
    word(UINT64_MAX); sized("a count of -1");
    word(1000000); byte(0); sized("a million items in a byte");
    word(1); item("ruby", 1, 7, 0, 0); byte(0); sized("a byte too many");
    word(1); item("ruby", 2, 7, 0, 0); sized("a kind that is none");
    word(1); item("ruby", 1, 40000, 0, 0); sized("a weight above Int16");
    word(1); item("ruby", 1, (uint64_t)-40000, 0, 0); sized("a weight below Int16");
    word(1); item("ruby", 1, 7, 12345, 0); sized("an owner that is no object");
    word(1); item("r\xffy", 1, 7, 0, 0); sized("a name that is not UTF-8");
    word(1); word(1u << 30); sized("a name longer than the bytes");
    vault_Box *box = NULL;
    vault_Box_new(runtime, &box);
    word(1); item("ruby", 1, 7, (uint64_t)(uintptr_t)box, 0); sized("an owner");
    vault_Box_release(box);
    word(1); item("ruby", 1, 7, (uint64_t)(uintptr_t)box, 0); sized("an owner let go");
    for (int k = 0; k < 400; k++) { word(1); item("x", 0, 0, 0, 1); used -= 8; }
    word(0); sized("400 items one inside the other");
    say("NULL with a length", vault_size_p(runtime, NULL, 8, &out));
    say("a length of -1", vault_size_p(runtime, "abc", (size_t)-1, &out));
    word(2); text("a"); byte(1); word(2); word(0); word(0); text("b"); byte(0);
    say("a map", vault_sums_p(runtime, (const char *)room, used, &out));
    printf("  %" PRId64 "\n", out);
    used = 0;
    word(1); text("a"); byte(9);
    say("a byte that is neither 0 nor 1", vault_sums_p(runtime, (const char *)room, used, &out));
    used = 0;
    double huge = 1e300;
    word(1); text("a"); byte(1); word(1); memcpy(room + used, &huge, 8); used += 8;
    say("a Float32 of 1e300", vault_sums_p(runtime, (const char *)room, used, &out));
    used = 0;
    say("a record that is NULL", vault_swap_p(runtime, NULL, NULL));
    vault_Pair pair = { 1, true }, back;
    memset((char *)&pair + 8, 0x55, 1);
    say("a bool of 0x55", vault_swap_p(runtime, &pair, &back));
    printf("  %" PRId64 " %d\n", back.left, (int)back.right);
    vault_string made;
    say("a value that holds itself", vault_endless_p(runtime, &made));
    printf("  %s\n", made.utf8 == NULL ? "nothing to free" : "something");
}

/* Eight threads, a runtime each: everyone reads its own error, and lets go of what the others made. */
#define THREADS 8
#define TURNS 4000
static _Atomic(vault_Box *) shelf[THREADS];
static _Atomic int wrong;

static void *work(void *number) {
    int me = (int)(intptr_t)number;
    vault_runtime *own = NULL;
    if (vault_runtime_shared(&own) != VAULT_OK)
        wrong++;
    char code[32], message[64];
    snprintf(code, sizeof code, "E%d", me);
    snprintf(message, sizeof message, "refused: E%d", me);
    for (int k = 0; k < TURNS; k++) {
        int64_t out = 0;
        vault_Box *box = NULL;
        if (vault_Box_new(own, &box) != VAULT_OK || vault_Box_open(own, box, &out) != VAULT_OK || out != 1)
            wrong++;
        if (vault_fails(own, code, strlen(code), &out) != VAULT_FAILED || strcmp(vault_error_code(own), code) != 0 ||
                strcmp(vault_error_message(own), message) != 0)
            wrong++;
        /* Left for another thread, which lets go of it; what was there goes now. */
        vault_Box_release(atomic_exchange(&shelf[(me + k) % THREADS], box));
        vault_string back;
        if (vault_echo(own, message, strlen(message), &back) != VAULT_OK || strcmp(back.utf8, message) != 0)
            wrong++;
        vault_string_free(&back);
    }
    vault_runtime_destroy(own);
    return NULL;
}

static uint64_t blocks(void) {
    FrogletMemoryStats stats = { .size = sizeof stats };
    vault_memory_collect(runtime, 0);
    vault_memory_trim(runtime, 0);
    vault_memory_stats(runtime, &stats);
    return stats.live_blocks;
}

static void threads(void) {
    uint64_t before = blocks();
    pthread_t running[THREADS];
    for (int k = 0; k < THREADS; k++)
        pthread_create(&running[k], NULL, work, (void *)(intptr_t)k);
    for (int k = 0; k < THREADS; k++)
        pthread_join(running[k], NULL);
    for (int k = 0; k < THREADS; k++)
        vault_Box_release(shelf[k]);
    printf("%d threads, %d turns each: %d wrong answers, %s\n", THREADS, TURNS, (int)wrong,
        blocks() <= before + 8 ? "nothing left behind" : "blocks left behind");
    int64_t out = 0;
    before = blocks();
    for (int k = 0; k < 100000; k++) {
        vault_string made;
        vault_boxes_p(runtime, 2, &made);
        uint64_t number;
        for (int b = 0; b < 2; b++) {
            memcpy(&number, made.utf8 + 8 + 8 * b, 8);
            vault_Box_release((vault_Box *)(uintptr_t)number);
        }
        vault_string_free(&made);
        vault_size_p(runtime, "bad", 3, &out);
    }
    printf("100000 calls: %s\n", blocks() <= before + 8 ? "nothing left behind" : "blocks left behind");
}

int main(void) {
    if (vault_runtime_create(&runtime) != VAULT_OK)
        return 1;
    runtimes();
    objects();
    texts();
    bytes();
    threads();
    vault_runtime_destroy(runtime);
    int64_t out = 0;
    printf("after the end: %d\n", (int)vault_count(runtime, &out));
    vault_runtime *again = NULL;
    printf("shared: %d\n", (int)vault_runtime_shared(&again));
    vault_count(again, &out);
    vault_runtime_destroy(again);
    vault_runtime_shared(&again);
    vault_count(again, &out);
    printf("the shared library stays: %" PRId64 "\n", out);
    vault_runtime_destroy(again);
    return 0;
}
