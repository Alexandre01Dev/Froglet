/* Functions given to a library: what they are told, what they answer, and that each is released once, whatever happens. */
#include "calls.h"

#include <inttypes.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static calls_runtime *rt;
static int released, called;

static void release(void *context) {
    (void)context;
    released++;
}

static int64_t word(const char *at) {
    int64_t value;
    memcpy(&value, at, sizeof value);
    return value;
}

static int32_t answer(calls_string *result, int64_t value) { return calls_string_set(result, (const char *)&value, sizeof value); }

static int32_t error(calls_string *result, const char *code, const char *message) {
    char bytes[256];
    int64_t count = (int64_t)strlen(code);
    size_t at = 8 + (size_t)count;
    memcpy(bytes, &count, 8);
    memcpy(bytes + 8, code, (size_t)count);
    count = (int64_t)strlen(message);
    memcpy(bytes + at, &count, 8);
    memcpy(bytes + at + 8, message, (size_t)count);
    calls_string_set(result, bytes, at + 8 + (size_t)count);
    return 1;
}

static void told(const char *what, int32_t status) {
    printf("%s: %d %s %s\n", what, (int)status, calls_error_code(rt), calls_error_message(rt));
}

/* How many functions were released since the last time. */
static void counted(int right) {
    printf("  released %d%s\n", released, released == right ? "" : ", which is WRONG");
    released = 0;
}

/* (String, Int): Int */
static int32_t lengths(void *context, const char *arguments, size_t length, calls_string *result) {
    int64_t count = word(arguments);
    if (length != 16 + (size_t)count) return error(result, "LENGTH", "not one text and one number");
    printf("  '%.*s' %" PRId64 "\n", (int)count, arguments + 8, word(arguments + 8 + count));
    return answer(result, count * *(int64_t *)context);
}

/* (Int): Int */
static int32_t doubles(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)length;
    called++;
    return answer(result, word(arguments) * 2);
}

static int32_t refuses(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)arguments, (void)length;
    return error(result, "MINE", "I would rather not.");
}

static int32_t says_nothing(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)arguments, (void)length, (void)result;
    return 7;
}

static int32_t answers_nothing(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)arguments, (void)length, (void)result;
    return 0;
}

static int32_t answers_too_much(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)arguments, (void)length;
    return calls_string_set(result, "\3\0\0\0\0\0\0\0abcd", 12);
}

static int32_t answers_no_text(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)arguments, (void)length;
    return calls_string_set(result, "\2\0\0\0\0\0\0\0\xc3\x28", 10);
}

static int32_t answers_a_text(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)context, (void)arguments, (void)length;
    return calls_string_set(result, "\3\0\0\0\0\0\0\0yes", 11);
}

/* (Token, List<Int?>): Token? The object it is given is its own; the one it answers with stays its own. */
static calls_Token *kept_token;
static int32_t change(void *context, const char *arguments, size_t length, calls_string *result) {
    calls_Token *given = (calls_Token *)(intptr_t)word(arguments);
    int64_t number = 0, again = 0;
    (void)context;
    /* The object, the count, then 1, null and 3. */
    printf("  %zu bytes, %" PRId64 " of them\n", length, word(arguments + 8));
    if (calls_Token_get_number(rt, given, &number) != CALLS_OK) return error(result, "TOKEN", "it is not alive");
    calls_Token_release(given);
    printf("  let go: %d\n", (int)calls_Token_get_number(rt, given, &again));
    if (calls_Token_new(rt, number + 1, &kept_token) != CALLS_OK) return 1;
    return answer(result, (int64_t)(intptr_t)kept_token);
}

/* Calls the library that calls it, as deep as `context` says. */
static int32_t nests(void *context, const char *arguments, size_t length, calls_string *result) {
    int *left = context;
    int64_t sum = 0;
    calls_string text = {0};
    calls_function same = {nests, context, release};
    (void)arguments, (void)length;
    if (--*left <= 0) return calls_string_set(result, "\4\0\0\0\0\0\0\0deep", 12);
    if (calls_tried(rt, &same, &text) != CALLS_OK) return 1;
    calls_string_free(&text);
    /* A failure inside is the inner call's own. */
    if (calls_each(rt, NULL, &same, &sum) != CALLS_MISUSE) return 1;
    return calls_string_set(result, "\2\0\0\0\0\0\0\0up", 10);
}

/* Forgets itself while it runs. */
static int32_t forgets(void *context, const char *arguments, size_t length, calls_string *result) {
    (void)length;
    if (calls_Keeper_forget(rt, context) != CALLS_OK) return 1;
    printf("  released while it runs: %d\n", released);
    return answer(result, word(arguments));
}

/* What a collector's thread does, while this function keeps the library busy: it may not wait for the call to end. */
static calls_runtime *spare;
static void *lets_go(void *context) {
    calls_runtime_destroy(spare);
    calls_Token_release(context);
    return NULL;
}

static int32_t collects(void *context, const char *arguments, size_t length, calls_string *result) {
    pthread_t collector;
    (void)length;
    pthread_create(&collector, NULL, lets_go, context);
    pthread_join(collector, NULL);
    return answer(result, word(arguments));
}

static void *presses(void *context) {
    calls_runtime *own = NULL;
    int64_t sum = 0, wrong = 0;
    calls_runtime_shared(&own);
    for (int turn = 0; turn < 5000; turn++) wrong += calls_Keeper_ask(own, context, turn, &sum) != CALLS_OK || sum != turn * 2;
    calls_runtime_destroy(own);
    return (void *)(intptr_t)wrong;
}

int main(void) {
    int64_t sum = 0, three = 3;
    calls_string text = {0};
    calls_List_String *names = NULL;
    calls_Keeper *keeper = NULL;
    calls_Token *token = NULL;
    const calls_function length = {lengths, &three, release}, twice = {doubles, NULL, release}, refusing = {refuses, NULL, release};
    const calls_function plain = {doubles, NULL, NULL}, nothing = {NULL, NULL, release};
    calls_runtime_shared(&rt);
    calls_List_String_new(rt, &names);
    calls_List_String_add(rt, names, "Zoé", 4);
    calls_List_String_add(rt, names, "", 0);

    told("each", calls_each(rt, names, &length, &sum));
    printf("  %" PRId64 "\n", sum);
    counted(1);
    told("two of them", calls_chain(rt, &twice, "four", 4, &twice, &sum));
    printf("  %" PRId64 "\n", sum);
    counted(2);
    told("one without a release", calls_chain(rt, &twice, "four", 4, &plain, &sum));
    counted(1);
    told("the text between them is wrong", calls_chain(rt, &twice, "\xff", 1, &twice, &sum));
    counted(2);
    told("the first is NULL", calls_chain(rt, NULL, "four", 4, &twice, &sum));
    counted(1);
    told("the second calls nothing", calls_chain(rt, &twice, "four", 4, &nothing, &sum));
    counted(2);
    told("a runtime that is none", calls_chain(NULL, &twice, "four", 4, &twice, &sum));
    counted(2);
    told("names that are none", calls_each(rt, NULL, &length, &sum));
    counted(1);
    told("it refuses", calls_chain(rt, &twice, "four", 4, &refusing, &sum));
    counted(2);

    const struct { const char *what; int32_t (*call)(void *, const char *, size_t, calls_string *); } wrong[] = {
        {"a text", answers_a_text}, {"an error of its own", refuses}, {"an error it does not say", says_nothing},
        {"no answer", answers_nothing}, {"an answer too long", answers_too_much}, {"a text that is not UTF-8", answers_no_text}};
    for (size_t k = 0; k < sizeof wrong / sizeof *wrong; k++) {
        const calls_function given = {wrong[k].call, NULL, release};
        int32_t status = calls_tried(rt, &given, &text);
        printf("%s: %d %s\n", wrong[k].what, (int)status, text.utf8);
        calls_string_free(&text);
    }
    counted(6);

    int deep = 50;
    const calls_function nested = {nests, &deep, release};
    told("50 calls one inside the other", calls_tried(rt, &nested, &text));
    printf("  %s\n", text.utf8);
    calls_string_free(&text);
    counted(50 + 49);

    const calls_function changing = {change, NULL, release};
    calls_Token_new(rt, 41, &token);
    told("an object in and out", calls_swapped(rt, token, &changing, &sum));
    printf("  %" PRId64 "\n", sum);
    calls_Token_release(token);
    calls_Token_release(kept_token);
    counted(1);

    calls_Keeper_new(rt, &keeper);
    calls_Keeper_keep(rt, keeper, &twice);
    counted(0);
    pthread_t threads[4];
    void *failures = NULL;
    int64_t all = 0;
    for (int k = 0; k < 4; k++) pthread_create(&threads[k], NULL, presses, keeper);
    for (int k = 0; k < 4; k++) {
        pthread_join(threads[k], &failures);
        all += (int64_t)(intptr_t)failures;
    }
    printf("kept, and called by 4 threads: %d calls, %" PRId64 " wrong\n", called, all);
    calls_Keeper_forget(rt, keeper);
    counted(1);
    const calls_function forgetting = {forgets, keeper, release};
    calls_Keeper_keep(rt, keeper, &forgetting);
    told("it forgets itself", calls_Keeper_ask(rt, keeper, 5, &sum));
    printf("  %" PRId64 "\n", sum);
    counted(1);
    calls_Keeper_keep(rt, keeper, &twice);
    calls_Keeper_release(keeper);
    counted(1);

    calls_runtime_shared(&spare);
    calls_Token_new(rt, 1, &token);
    const calls_function collecting = {collects, token, release};
    told("another thread lets go meanwhile", calls_chain(rt, &collecting, "four", 4, &twice, &sum));
    printf("  %" PRId64 ", and both are gone: %d %d\n", sum, (int)calls_Token_get_number(rt, token, &three), (int)calls_chain(spare, &twice, "", 0, &twice, &sum));
    counted(4);

    for (int k = 0; k < 100000; k++) calls_chain(rt, &twice, "four", 4, &twice, &sum);
    printf("100000 calls\n");
    counted(200000);
    calls_List_String_release(names);
    calls_runtime_destroy(rt);
    return 0;
}
