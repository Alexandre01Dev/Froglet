/* The error path of each kind of call (the result cleared), empty collections, an enum value outside its variants
 * (c-abi.md, "Status and errors", "Handles", "Enums"). */
#include "edges.h"

#include <stdio.h>
#include <string.h>

static void failed(edges_runtime *runtime, const char *what, edges_status status, int cleared) {
    printf("%s: status %d, code '%s', message '%s', result cleared: %s\n", what, (int)status,
        edges_error_code(runtime), edges_error_message(runtime), cleared ? "yes" : "no");
}

int main(void) {
    edges_runtime *runtime = NULL;
    if (edges_runtime_create(&runtime) != EDGES_OK)
        return 1;

    edges_string text = { (char *)"stale", 5 };
    failed(runtime, "String result", edges_word(runtime, true, &text), text.utf8 == NULL && text.length == 0);
    edges_word(runtime, false, &text);
    printf("String result: '%.*s'\n", (int)text.length, text.utf8);
    edges_string_free(&text);

    edges_Spot spot = { 7, 7 };
    failed(runtime, "record result", edges_spot(runtime, true, &spot), spot.x == 0 && spot.y == 0);
    edges_Colour colour = 5;
    failed(runtime, "enum result", edges_colour(runtime, true, &colour), colour == 0);
    edges_List_Int *list = (edges_List_Int *)(void *)&spot;
    failed(runtime, "handle result", edges_nothing(runtime, true, &list), list == NULL);

    edges_Box *box = (edges_Box *)(void *)&spot;
    failed(runtime, "constructor", edges_Box_new(runtime, -1, &box), box == NULL);
    printf("constructor: status %d\n", (int)edges_Box_new(runtime, 10, &box));
    int64_t share = 9;
    failed(runtime, "method", edges_Box_share(runtime, box, 0, &share), share == 0);
    edges_Box_share(runtime, box, 5, &share);
    printf("method: %lld\n", (long long)share);
    edges_Box_release(box);

    printf("empty list: status %d\n", (int)edges_nothing(runtime, false, &list));
    int64_t size = 9;
    printf("its size: status %d, %lld\n", (int)edges_sizeOf(runtime, list, &size), (long long)size);
    edges_List_Int_release(list);
    edges_Map_String_Int *counts = NULL;
    printf("empty map: status %d\n", (int)edges_noCounts(runtime, &counts));
    int64_t count = 9;
    printf("a count in it: status %d, %lld\n", (int)edges_count(runtime, counts, "a", 1, &count), (long long)count);
    edges_Map_String_Int_release(counts);

    edges_string name = { NULL, 0 };
    printf("Green's name: status %d, ", (int)edges_nameOf(runtime, edges_Colour_Green, &name));
    printf("'%.*s'\n", (int)name.length, name.utf8);
    edges_string_free(&name);
    edges_status status = edges_nameOf(runtime, 7, &name);
    printf("a colour outside the enum: status %d, code '%s'\n", (int)status, edges_error_code(runtime));

    edges_runtime_destroy(runtime);
    return 0;
}
