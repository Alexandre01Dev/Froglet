#include <stdio.h>
#include <string.h>

static size_t letters(const char *name) { return strlen(name); }

int main(void) {
    const char *who = NULL;
    printf("%zu\n", letters(who));
    return 0;
}
