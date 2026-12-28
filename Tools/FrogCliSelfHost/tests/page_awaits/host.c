/* A page's host with a loop: a list of timers, and a clock of its own so that a test waits for nothing it does not have to.
 * It prints what the page shows, and how the calls of its loop end. */
#include <stdio.h>
#include <string.h>
#include <time.h>
#include "page.h"

static page_runtime *runtime;
static int64_t message;
static struct { int64_t id, listener; double due; } timers[16];
static int timer_count;
static int64_t timer_last;
static int asked_timers, calls, most_timers;
/* FrogLight attaches its page before each call, and takes it away after it. */
static int each_time;
static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result);

static void before_call(void) {
    if (each_time)
        page_dom_attach(runtime, host, &each_time);
}

static void after_call(void) {
    if (each_time)
        page_dom_attach(runtime, NULL, NULL);
}

static double now(void) {
    struct timespec at;
    clock_gettime(CLOCK_MONOTONIC, &at);
    return (double)at.tv_sec * 1e3 + (double)at.tv_nsec / 1e6;
}

static void drop(int at) { timers[at] = timers[--timer_count]; }

static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
    (void)context;
    result->value = 5;
    if (call->op == 2) {
        timers[timer_count].id = result->value = ++timer_last;
        timers[timer_count].listener = call->other;
        timers[timer_count++].due = now() + (double)call->number;
        asked_timers++;
        most_timers = timer_count > most_timers ? timer_count : most_timers;
    } else if (call->op == 4) {
        for (int i = 0; i < timer_count; i++)
            if (timers[i].id == call->other) {
                drop(i);
                break;
            }
    } else if (call->op == 6) {
        message = call->other;
    } else if (call->text != NULL && call->op != 10) {
        printf("  shows '%.*s'\n", (int)call->text_length, call->text);
    }
}

/* Runs the timers that are due within `limit` milliseconds, as a host's loop does. Returns how long it took. */
static double loop(double limit) {
    double began = now(), end = began + limit;
    for (;;) {
        int first = -1;
        for (int i = 0; i < timer_count; i++)
            if (first < 0 || timers[i].due < timers[first].due)
                first = i;
        if (first < 0 || timers[first].due > end)
            return now() - began;
        while (now() < timers[first].due) {
            struct timespec wait = { 0, 200000 };
            nanosleep(&wait, NULL);
        }
        int64_t listener = timers[first].listener;
        drop(first);
        calls++;
        before_call();
        if (page_dom_dispatch(runtime, listener, 0) != PAGE_OK)
            printf("  the timer's call fails: %s %s\n", page_error_code(runtime), page_error_message(runtime));
        after_call();
        /* As FrogLight does with what no timer names any more. */
        if (page_dom_forget(runtime, listener) != PAGE_OK)
            printf("  not forgotten: %s\n", page_error_message(runtime));
    }
}

static void tell(const char *channel, const char *payload) {
    printf("%s '%s'\n", channel, payload);
    before_call();
    if (page_dom_message(runtime, message, channel, strlen(channel), payload, strlen(payload)) != PAGE_OK)
        printf("  fails: %s %s\n", page_error_code(runtime), page_error_message(runtime));
    after_call();
}

static void counted(void) {
    int64_t number = 0;
    page_counted(runtime, &number);
    printf("counted %lld\n", (long long)number);
}

static int whole(void) {
    double began = now();
    timer_count = most_timers = 0;
    if (page_runtime_create(&runtime) != PAGE_OK || page_dom_attach(runtime, host, NULL) != PAGE_OK || page_start(runtime) != PAGE_OK)
        return 1;
    loop(100);
    counted();
    tell("do", "ready");
    tell("do", "later");
    double took = loop(1000);
    printf("  waited for its time: %s\n", took >= 15 && took < 500 ? "yes" : "no");
    tell("do", "ask");
    tell("answer", "yes");
    tell("do", "ask");
    tell("refusal", "no");
    counted();
    tell("do", "both");
    loop(1000);
    calls = 0;
    tell("do", "yield");
    loop(1000);
    printf("  the host's own turns meanwhile: %d\n", calls);
    tell("do", "limit");
    loop(1000);
    tell("do", "cancel");
    loop(1000);
    tell("do", "lost");
    loop(1000);
    tell("do", "two lost");
    loop(1000);
    asked_timers = 0;
    tell("do", "far");
    tell("do", "near");
    printf("  timers it asked for: %d, set at once: %d\n", asked_timers, timer_count);
    loop(1000);
    printf("  and set for the far one: %d\n", timer_count);
    tell("do", "ready");
    printf("a wake that was not asked for: ");
    timer_count = 0;
    page_dom_attach(runtime, host, NULL);
    timer_count = 0;
    page_dom_attach(runtime, NULL, NULL);
    printf("%d\n", page_dom_dispatch(runtime, 65537, 0));
    page_runtime_destroy(runtime);
    /* A second life, whose first left an hour of sleep. */
    if (page_runtime_create(&runtime) != PAGE_OK || page_dom_attach(runtime, host, NULL) != PAGE_OK || page_start(runtime) != PAGE_OK)
        return 1;
    loop(100);
    counted();
    tell("do", "later");
    loop(1000);
    page_runtime_destroy(runtime);
    printf("in all, %s, with %d timer at most\n", now() - began < 5000 ? "a moment" : "too long", most_timers);
#ifdef FROGLET_TRACK_ALLOCATIONS
    printf("alive: %llu\n", (unsigned long long)page_debug_live_cells());
#endif
    return 0;
}

int main(void) {
    printf("attached once\n");
    if (whole() != 0)
        return 1;
    printf("attached for each call\n");
    each_time = 1;
    return whole();
}
