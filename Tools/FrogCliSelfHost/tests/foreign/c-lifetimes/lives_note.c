#include "lives_note.h"
#include <stdlib.h>

static void let_go(void *block) {
    if (block) free(block);
}
static void let_go_of(char **place) {
    free(*place);
    *place = NULL;
}
void note_free(Note *note) {
    char *body = note->body;
    let_go(note->title);
    let_go_of(&note->tag);
    let_go(note);
    free(body);
}
