/* A page's host for page.flet: it prints each WebGL call as it reads it, answers from a small table, calls the page back for
 * what it asked to be told, and lets each function go. It ends with FROGLET_LEAK_REPORT: nothing is left. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "page.h"

static page_runtime *runtime;
static const char *const methods[] = { "webgl2", "createBuffer", "bindBuffer", "bufferData", "readPixels", "createProgram", "getActiveUniform",
    "drawingBufferWidth", "lineWidth" };
static int64_t listeners[8];
static int listener_count;
static unsigned char out[256];
static size_t out_length;
static double told_size[2] = { 640, 480 };

static void put(const void *data, size_t length) { memcpy(out + out_length, data, length); out_length += length; }
static void put_u8(unsigned char v) { put(&v, 1); }
static void put_u32(unsigned v) { put(&v, 4); }
static void put_number(double v) { put_u8(3); put(&v, 8); }
static void put_thing(unsigned char kind, unsigned id) { put_u8(5); put_u8(kind); put_u32(3); put_u32(1); put_u32(id); put_u32(0); put_u32(0); }
static void put_text(const char *text) { put_u8(4); put_u32((unsigned)strlen(text)); put(text, strlen(text)); }

static void show(const unsigned char *at, const unsigned char *end, const unsigned char *array) {
    while (at < end) {
        unsigned char tag = *at++;
        unsigned count = 0;
        double number;
        int64_t whole;
        if (tag == 0) printf(" null");
        else if (tag == 1) printf(" %s", *at++ ? "true" : "false");
        else if (tag == 2) { memcpy(&whole, at, 8); at += 8; printf(" %lld", (long long)whole); }
        else if (tag == 3) { memcpy(&number, at, 8); at += 8; printf(" %.2f", number); }
        else if (tag == 4) { memcpy(&count, at, 4); printf(" '%.*s'", (int)count, at + 4); at += 4 + count; }
        else if (tag == 5) { memcpy(&count, at + 9, 4); printf(" <%d #%u>", *at, count); at += 21; }
        else if (tag == 6) { memcpy(&count, at, 4); at += 4; printf(" list of %u:", count); }
        else if (tag == 7) { unsigned char kind = *at++; memcpy(&count, at, 4); at += 4; printf(" array %d of %u bytes, first %d", kind, count, array[0]); }
        else if (tag == 8) { memcpy(&whole, at, 8); at += 8; printf(" node %lld", (long long)whole); }
        else { printf(" ?%d", tag); return; }
    }
    printf("\n");
}

static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
    const unsigned char *text = (const unsigned char *)call->text;
    (void)context;
    out_length = 0;
    switch (call->op) {
    case 1: result->value = 1; return;
    case 4: printf("  cancelled %lld\n", (long long)call->other); return;
    case 11: result->value = 10; return;                                /* querySelector */
    case 220: {
        unsigned method;
        memcpy(&method, text + 4, 4);
        printf("  %s", methods[method]);
        show(text + 8, text + call->text_length, (const unsigned char *)call->text2);
        if (method == 0) put_thing(20, 0);
        else if (method == 1) put_thing(1, 5);
        else if (method == 4) { put_u8(10); put_u32(4); put("\x0A\x14\x1E\x28", 4); }
        else if (method == 5) put_thing(5, 6);
        else if (method == 6) { put_u8(9); put_u8(1); put_u8(6); put_u32(3); put_number(2); put_number(5126); put_text("color"); }
        else if (method == 7) put_number(300);
        else if (method == 8) { result->status = 1; result->text = "no line that wide"; result->text_length = 17; return; }
        else put_u8(1);
        break;
    }
    case 221:
        result->value = -1;
        for (int i = 0; i < 9; i++)
            if (strlen(methods[i]) == call->text_length && memcmp(methods[i], call->text, call->text_length) == 0) result->value = i;
        return;
    case 222: case 223: case 224:
        printf("  asked %u node %lld number %lld '%.*s'\n", call->op, (long long)call->node, (long long)call->number, (int)call->text_length,
            call->text != NULL ? call->text : "");
        listeners[listener_count++] = call->other;
        result->value = 70 + listener_count;
        return;
    case 226: /* news: a size, then whether it is seen, nothing, a file */
        if (listener_count == 1) { put_u8(6); put_u32(2); put_number(told_size[0]); put_number(told_size[1]); }
        else if (listener_count == 2) { put_u8(2); put_u8(1); }
        else if (listener_count == 3) put_u8(1);
        else { put_u8(7); put_u8(1); put_u32(3); put("abc", 3); }
        break;
    case 227: put_number(16.5); break;
    default:
        printf("  op %u node %lld '%.*s'\n", call->op, (long long)call->node, (int)call->text_length, call->text != NULL ? call->text : "");
        return;
    }
    result->text = (const char *)out;
    result->text_length = out_length;
    result->has_text = 1;
}

static void text(const char *name, page_status (*ask)(page_runtime *, page_string *)) {
    page_string said = { 0 };
    page_status status = ask(runtime, &said);
    if (status == PAGE_OK) printf("%s: %.*s\n", name, (int)said.length, said.utf8);
    else printf("%s failed: %d %s %s\n", name, status, page_error_code(runtime), page_error_message(runtime));
    page_string_free(&said);
}

int main(void) {
    int64_t kept[8];
    if (page_runtime_create(&runtime) != PAGE_OK || page_dom_attach(runtime, host, NULL) != PAGE_OK) return 1;
    text("arrays", page_arrays);
    text("matrices", page_matrices);
    text("opens", page_opens);
    text("refused", page_refused);
    printf("waits: %d\n", page_waits(runtime));
    int count = listener_count;
    memcpy(kept, listeners, sizeof kept);
    for (listener_count = 0; listener_count < count; listener_count++) {
        page_status called = page_dom_dispatch(runtime, kept[listener_count], 0);
        /* (One after the other: a call's arguments are worked out in the order the compiler likes, the last first on Windows.) */
        int forgotten = (int)page_dom_forget(runtime, kept[listener_count]);
        int again = page_dom_dispatch(runtime, kept[listener_count], 0) != PAGE_OK;
        printf("told %d: %d, forgotten %d, again %d\n", listener_count, called, forgotten, again);
    }
    page_runtime_destroy(runtime);
    return 0;
}
