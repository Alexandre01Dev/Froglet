#include "view.h"
#include <string.h>
static const char request[] = "GET / HTTP/1.1\nCookie: secret";
void split(const char *text, char at, void (*each)(void *user, const char *data, size_t size), void *user) {
    const char *end;
    while ((end = strchr(text, at)) != NULL) { each(user, text, (size_t)(end - text)); text = end + 1; }
    each(user, text, strlen(text));
}
void each_name(void (*each)(const char *name, int count, void *user), void *user) { each("ada", 1000, user); each(NULL, 2, user); }
void each_row(void (*each)(const int *cells, int count, const uint8_t *bytes, size_t length, void *user), void *user) {
    int cells[] = { 1, -2, 3 };
    uint8_t bytes[] = { 255, 0 };
    each(cells, 3, bytes, 2, user);
    each(NULL, 0, NULL, 0, user);
}
const char *first_line(size_t *length) { *length = strchr(request, '\n') - request; return request; }
static const uint8_t secret[32] = { 1, 2, 3 };
const uint8_t *key(void) { return secret; }
const uint8_t *key_bytes(size_t *size) { *size = 4; return secret; }
const double *measures(int *count) { static const double all[] = { 1.5, 2.5 }; *count = 2; return all; }
View word(int at) { return at == 0 ? (View){ request, 3, 1 } : at == 1 ? (View){ request + 4, 1, 2 } : (View){ NULL, 0, 3 }; }
const char *name_of(int k) { return k == 1 ? "ada" : NULL; }
struct Pond { int depth; };
Pond *pond_of(int k) { static Pond pond = { 3 }; return k == 1 ? &pond : NULL; }
int pond_depth(const Pond *pond) { return pond->depth; }
