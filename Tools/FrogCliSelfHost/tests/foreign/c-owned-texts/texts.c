#include "texts.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct { const char *text; size_t length; } Entry;
static const char *all[8];
static Entry entry;
static const char *hooked, *handled;
static void keep_hooked(const char *text) { hooked = text; }
static void keep_handled(const char *text) { handled = text; }
static void (*hook)(const char *) = keep_hooked;
static void (*handlers[1])(const char *) = { keep_handled };

char *by_cast(int n) { char *text = malloc(40); snprintf(text, 40, "cast %d of a long text", n); all[0] = (const char *)text; return text; }
char *by_choice(int n) { char *text = malloc(40); snprintf(text, 40, "choice %d of a long text", n); all[1] = n > 0 ? text : "small"; return text; }
char *by_middle(int n) { char *text = malloc(40); snprintf(text, 40, "  middle %d of a long text", n); all[2] = text + 2; return text; }
char *by_hook(int n) { char *text = malloc(40); snprintf(text, 40, "hook %d of a long text", n); (*hook)(text); all[3] = hooked; return text; }
char *by_table(int n) { char *text = malloc(40); snprintf(text, 40, "table %d of a long text", n); handlers[0](text); all[4] = handled; return text; }
char *by_struct(int n) { char *text = malloc(40); sprintf(text, "struct %d of a long text", n); entry = (Entry){ text, strlen(text) }; all[5] = entry.text; return text; }
char *by_result(int n) { char *text = malloc(40); text[0] = 0; all[6] = strcat(text, n > 0 ? "result of a long text" : ""); return text; }
char *by_address(int n) { char *text = malloc(40); snprintf(text, 40, "address %d of a long text", n); all[7] = &text[0]; return text; }
const char *kept(int which) { return all[which]; }

char *plain(int n) { char *text = (char *)malloc(1000); if (!text) return NULL; memset(text, 'p', 999); text[999] = '\0'; text[0] = (char)('a' + n % 26); return text; }
char *tested(int n) {
    char *text;
    if ((text = malloc(1000)) == NULL) return NULL;
    if (n < 0) { free(text); return NULL; }
    memset(text, 't', 999);
    text[strlen("x") + 998] = 0;
    return text;
}
char *grown(int n) {
    char *text = malloc(10);
    text = realloc(text, 1000);
    strcpy(text, "grown");
    if (n > 3) strcat(text, " more");
    return (char *)text;
}

static int freed_by_us;
static char *join(const char *a, const char *b) { char *made = malloc(strlen(a) + strlen(b) + 1); strcpy(made, a); strcat(made, b); return made; }
char *greet_hello(const char *name) { return join("hello ", name); }
char *greet_bye(const char *name) { return join("bye ", name); }
char *greet_static(void) { static char text[] = "static"; return text; }
void greet_free(char *text) { freed_by_us++; free(text); }
int freed(void) { return freed_by_us; }
void stir(void) {
    void *blocks[400];
    for (int i = 0; i < 400; i++) { size_t size = 16 + i % 40 * 8; blocks[i] = malloc(size); memset(blocks[i], '#', size); }
    for (int i = 0; i < 400; i++) free(blocks[i]);
}
