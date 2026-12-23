#include "log.h"
#include <stdlib.h>
#include <string.h>

static const char *now = "";
void log_prefix_is(const char *prefix) { now = prefix; }
const char *log_prefix(void) { return now; }

static Item items[16];
static int bought;
void shop(const Item *item) { items[bought++ % 16] = *item; }
void shop_by_value(Item item) {
    Item copy = item;
    copy.price += 1;
    items[bought++ % 16] = copy;
}
const char *shop_name(int at) { return items[at % 16].name; }

static const double *shown;
static int many;
void plot(const double *values, int n) { shown = values; many = n; }
double plot_sum(void) { double sum = 0; for (int i = 0; i < many; i++) sum += shown[i]; return sum; }

static struct { const char *const *words; int count; } menu;
void choices(const char *const *words, int count) { menu.words = words; menu.count = count; }
const char *choice(int at) { return at < menu.count ? menu.words[at] : NULL; }

static const Options *current;
void options_are(const Options *options) { if (options != NULL) current = options; }
const char *options_title(void) { return current->title; }
int options_size(void) { return current->size; }

static const char *part;
static void keep_it(int unused, const char *what) { (void)unused; part = what; }
void after_colon(const char *text) {
    const char *at = strchr(text, ':');
    keep_it(1, at == NULL ? text : at + 1);
}
const char *rest(void) { return part; }

static char *own;
void remember(const char *text) {
    size_t length = strlen(text);
    free(own);
    own = malloc(length + 1);
    memcpy(own, text, length + 1);
}
const char *remembered(void) { return own; }

static void (*teller)(int number, void *user);
static void *teller_user;
void each_time(void (*tell)(int number, void *user), void *user) { teller = tell; teller_user = user; }
void tell(int number) { teller(number, teller_user); }

void stir(void) {
    void *blocks[400];
    for (int i = 0; i < 400; i++) { size_t size = 16 + i % 40 * 8; blocks[i] = malloc(size); memset(blocks[i], '#', size); }
    for (int i = 0; i < 400; i++) free(blocks[i]);
}

static float *buffer;
void set_buffer(float *samples, int count) { buffer = samples; buffer[0] = (float)count; }
