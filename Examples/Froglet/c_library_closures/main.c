/*
 * main.c — calls the Froglet library tree.flet from C.
 *
 *     frog build --lib tree.flet -o build
 *     cc -std=c11 -I build main.c build/libtree.a -lm -o tree
 *     ./tree
 *
 * Every call returns a status; a String comes back owned by the caller, freed with tree_string_free().
 */
#include "tree.h"

#include <stdio.h>

/* Prints why a call failed, and says whether it did. */
static int failed(tree_runtime *runtime, tree_status status, const char *what) {
    if (status == TREE_OK)
        return 0;
    printf("%s failed (status %d): %s %s\n", what, (int)status, tree_error_code(runtime), tree_error_message(runtime));
    return 1;
}

int main(void) {
    tree_runtime *runtime = NULL;
    if (tree_runtime_create(&runtime) != TREE_OK) {
        fprintf(stderr, "the library did not start: %s\n", tree_error_message(runtime));
        tree_runtime_destroy(runtime);
        return 1;
    }

    /* Each row is drawn by a closure that captured its process: a record of Strings, a list and an optional. */
    tree_string text = { NULL, 0 };
    if (!failed(runtime, tree_render(runtime, &text), "render")) {
        printf("%s", text.utf8);
        tree_string_free(&text);
    }

    tree_string widest = { NULL, 0 };
    if (!failed(runtime, tree_widest(runtime, &widest), "widest")) {
        printf("widest name: %s\n", widest.utf8);
        tree_string_free(&widest);
    }

    int64_t children = 0;
    if (!failed(runtime, tree_childCount(runtime, &children), "childCount"))
        printf("children: %lld\n", (long long)children);

    tree_runtime_destroy(runtime);
    return 0;
}
