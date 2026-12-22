#include "box.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
struct Box { int size; char *label; };
static int alive;
Box *box_new(int size) { Box *box = malloc(sizeof *box); box->size = size; box->label = strdup("a box"); alive++; return box; }
Box *box_copy(const Box *box) { return box_new(box->size); }
void box_free(Box *box) { alive--; free(box->label); free(box); }
int box_size(const Box *box) { return box->size; }
int boxes_alive(void) { return alive; }
char *made_text(int n) {
    char *text = (char *)malloc(32);
    if (text == NULL) return NULL;
    snprintf(text, 32, "made %d", n);
    return text;
}
char *static_text(int n) {
    static char text[32];
    snprintf(text, sizeof text, "static %d", n);
    return text;
}
char *box_label(Box *box) { return box->label; }
