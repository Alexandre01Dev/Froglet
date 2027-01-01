/* A page's host for page.flet: it answers each call of the library from a small table, prints what it was asked, and
 * then calls the library the wrong way in each manner the header allows. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "page.h"

static page_runtime *runtime;
static int quiet;
static int64_t click, message, timer, last;
static const char *inside;

static void answer_text(FrogletDomResult *result, const char *text) {
    result->text = text;
    result->text_length = strlen(text);
    result->has_text = 1;
}

static void refuse(FrogletDomResult *result, int32_t status, const char *why) {
    result->status = status;
    answer_text(result, why);
}

static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
    static const int64_t rows[] = { 21, 22, 23 };
    if (!quiet) {
        printf("  %s: %u node %lld", (const char *)context, call->op, (long long)call->node);
        if (call->text != NULL)
            printf(" '%.*s'", (int)call->text_length, call->text);
        if (call->text2 != NULL)
            printf(" '%.*s'", (int)call->text2_length, call->text2);
        printf("\n");
    }
    if (inside != NULL && strcmp(inside, "destroy") == 0) {
        page_runtime_destroy(runtime);
        inside = NULL;
    }
    if (inside != NULL) {
        /* The host may not come back into the library before it answered. */
        page_status status = strcmp(inside, "dispatch") == 0 ? page_dom_dispatch(runtime, click, 5)
            : strcmp(inside, "forget") == 0 ? page_dom_forget(runtime, click)
            : strcmp(inside, "attach") == 0 ? page_dom_attach(runtime, NULL, NULL) : page_start(runtime);
        printf("%s from inside a page call: %d\n", inside, status);
        inside = NULL;
    }
    switch (call->op) {
    case 1: result->value = 1; break;                                   /* document */
    case 2: timer = last = call->other; result->value = 7; break;       /* setTimeout */
    case 6: message = call->other; break;                               /* onMessage */
    case 10:                                                            /* getElementById */
        result->value = strncmp(call->text, "missing", 7) == 0 ? 0 : 10;
        break;
    case 11:                                                            /* querySelector */
        if (strcmp(call->text, "refused") == 0)
            refuse(result, 1, "a selector this host does not read");
        else if (strcmp(call->text, "gone") == 0)
            refuse(result, 2, "no such node");
        else
            result->status = 3;
        break;
    case 12: result->nodes = rows; result->node_count = 3; break;       /* querySelectorAll */
    case 15: result->value = 2; break;                                  /* documentElement */
    case 30: click = call->other; break;                                /* addEventListener */
    case 47:                                                            /* getAttribute */
        answer_text(result, strcmp(call->text, "data-platform") == 0 ? "android" : "mobile");
        break;
    case 190: answer_text(result, "true"); break;                       /* std.system */
    default:
        result->value = 5;
        answer_text(result, "text");
        break;
    }
}

static void say(const char *what, page_status status) {
    printf("%s: %d %s %s\n", what, status, page_error_code(runtime), page_error_message(runtime));
}

static void text_of(const char *what, page_status (*call)(page_runtime *, page_string *)) {
    page_string text = { NULL, 0 };
    page_status status = call(runtime, &text);
    if (status == PAGE_OK)
        printf("%s: %s\n", what, text.utf8);
    else
        say(what, status);
    page_string_free(&text);
}

int main(void) {
    int64_t number = 0;
    if (page_runtime_create(&runtime) != PAGE_OK)
        return 1;
    text_of("no page", page_fails);
    say("attach", page_dom_attach(runtime, host, "page"));
    say("start", page_start(runtime));
    say("click", page_dom_dispatch(runtime, click, 5));
    say("timer", page_dom_dispatch(runtime, timer, 0));
    say("message", page_dom_message(runtime, message, "chat", 4, "h\xC3\xA9", 3));
    text_of("types", page_types);
    text_of("refusals", page_refusals);
    say("rows", page_rows(runtime, &number));
    printf("rows: %lld\n", (long long)number);
    text_of("device", page_device);
    say("traced", page_traced(runtime, &number));
    printf("traced: %lld\n", (long long)number);

    /* The wrong calls. */
    quiet = 1;
    say("no listener", page_dom_dispatch(runtime, 0, 5));
    say("a listener never handed", page_dom_dispatch(runtime, 4000, 5));
    say("a negative listener", page_dom_dispatch(runtime, INT64_MIN, 5));
    say("a message to no listener", page_dom_message(runtime, 77, "a", 1, "b", 1));
    say("a click without its event", page_dom_dispatch(runtime, message, 0));
    say("an event where a message goes", page_dom_dispatch(runtime, message, 5));
    say("a channel that is not UTF-8", page_dom_message(runtime, message, "\xFF\xFE", 2, "b", 1));
    say("a payload cut in a character", page_dom_message(runtime, message, "a", 1, "h\xC3", 2));
    say("a channel of no address", page_dom_message(runtime, message, NULL, 5, "b", 1));
    printf("no runtime: %d %d %d %d\n", page_dom_attach(NULL, host, NULL), page_dom_dispatch(NULL, 1, 1),
        page_dom_message(NULL, 1, "", 0, "", 0), page_dom_forget(NULL, 1));
    {
        /* Not a runtime at all. */
        static uint64_t other[64];
        page_runtime *wrong = (page_runtime *)(void *)other;
        printf("another runtime: %d %d %d\n", page_dom_attach(wrong, host, NULL), page_dom_dispatch(wrong, click, 5),
            page_dom_forget(wrong, click));
    }
    for (const char *const *way = (const char *const[]){ "dispatch", "forget", "attach", "start", NULL }; *way != NULL; way++) {
        inside = *way;
        text_of("it goes on", page_types);
    }

    /* What the host names no more is let go, and its place taken again. */
    say("forget", page_dom_forget(runtime, timer));
    say("forget it twice", page_dom_forget(runtime, timer));
    say("a timer let go", page_dom_dispatch(runtime, timer, 0));
    for (int round = 0; round < 50; round++) {
        if (page_listens(runtime, 2000) != PAGE_OK) {
            say("listens", PAGE_FAILED);
            break;
        }
        for (int64_t index = last; index > 0; index--)
            if (index != click && index != message)
                page_dom_forget(runtime, index);
    }
    printf("100000 listeners, the last at %s 2100\n", last <= 2100 ? "or before" : "after");
    say("70000 at once", page_listens(runtime, 70000));
    say("click", page_dom_dispatch(runtime, click, 5));
    say("detach", page_dom_attach(runtime, NULL, NULL));
    text_of("detached", page_fails);
    page_runtime_destroy(runtime);
#ifdef FROGLET_TRACK_ALLOCATIONS
    printf("alive: %llu\n", (unsigned long long)page_debug_live_cells());
#endif

    /* Destroyed while the host answers a call, as by a page that closes its window: that call ends, and the runtime with it. */
    if (page_runtime_create(&runtime) != PAGE_OK || page_dom_attach(runtime, host, "page") != PAGE_OK || page_start(runtime) != PAGE_OK)
        return 1;
    inside = "destroy";
    text_of("destroyed from inside a page call, which ends", page_types);
    say("the next call", page_dom_dispatch(runtime, click, 5));
#ifdef FROGLET_TRACK_ALLOCATIONS
    printf("alive: %llu\n", (unsigned long long)page_debug_live_cells());
#endif
    if (page_runtime_create(&runtime) != PAGE_OK || page_dom_attach(runtime, host, "page") != PAGE_OK)
        return 1;
    say("another one starts", page_start(runtime));
    page_runtime_destroy(runtime);
#ifdef FROGLET_TRACK_ALLOCATIONS
    printf("alive: %llu\n", (unsigned long long)page_debug_live_cells());
#endif
    return 0;
}
