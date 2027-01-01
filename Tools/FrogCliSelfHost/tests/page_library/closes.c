/* A page that closes its window: while it answers the page's question number `at`, the host destroys the runtime and frees what it gave as
 * its context. It is never called again, the call ends, no cell is left, and another runtime starts. One `at` after the other, until a
 * call asks fewer questions than that. Built with the checker of memory: a call on what was freed stops the program. */
#include "page.h"
#include <stdio.h>
#include <stdlib.h>

typedef struct Window { int asked, closes_at; } Window;

static page_runtime *runtime;
static int closed, after;

static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
    Window *window = context;
    (void)call;
    if (closed) {
        after++;
        return;
    }
    result->value = 5;
    if (++window->asked == window->closes_at) {
        closed = 1;
        page_runtime_destroy(runtime);
        free(window);
    }
}

/* One life: started, then closed while it answers question `at` of `call` (NULL: of its start). False when that asks fewer. */
static int closes(int at, page_status (*call)(page_runtime *, page_string *)) {
    Window *window = calloc(1, sizeof *window);
    page_string text = { NULL, 0 };
    closed = 0;
    if (window == NULL || page_runtime_create(&runtime) != PAGE_OK || page_dom_attach(runtime, host, window) != PAGE_OK)
        exit(1);
    if (call != NULL && page_start(runtime) != PAGE_OK)
        exit(1);
    window->asked = 0;
    window->closes_at = at;
    if (call != NULL)
        call(runtime, &text);
    else
        page_start(runtime);
    page_string_free(&text);
    if (closed && page_start(runtime) != PAGE_MISUSE)
        exit(2);
    if (!closed) {
        page_runtime_destroy(runtime);
        free(window);
    }
#ifdef FROGLET_TRACK_ALLOCATIONS
    if (page_debug_live_cells() != 0)
        exit(3);
#endif
    return closed;
}

int main(void) {
    int starts = 0, calls = 0;
    while (closes(starts + 1, NULL)) starts++;
    while (closes(calls + 1, page_types)) calls++;
    printf("closed at each question: %s of its start, %s of a call; the host called %d times after that\n",
        starts > 3 ? "more than 3" : "too few", calls > 1 ? "more than 1" : "too few", after);
    return 0;
}
