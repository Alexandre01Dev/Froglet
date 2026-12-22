/* The native library of ../Extern.sh: every shape of C function an extern declares (shapes.flet), and what libc.flet
 * needs to know of the system. */
#include <errno.h>
#include <fcntl.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/stat.h>

int8_t add_i8(int8_t a, int8_t b) { return (int8_t)(a + b); }
int16_t add_i16(int16_t a, int16_t b) { return (int16_t)(a + b); }
int32_t add_i32(int32_t a, int32_t b) { return a + b; }
int32_t sub_i32(int32_t a, int32_t b) { return a - b; }
int64_t add_i64(int64_t a, int64_t b) { return a + b; }
uint8_t add_u8(uint8_t a, uint8_t b) { return (uint8_t)(a + b); }
uint16_t add_u16(uint16_t a, uint16_t b) { return (uint16_t)(a + b); }
uint32_t add_u32(uint32_t a, uint32_t b) { return a + b; }
uint64_t add_u64(uint64_t a, uint64_t b) { return a + b; }
float half_f32(float a) { return a / 2; }
double half_f64(double a) { return a / 2; }
bool negate(bool a) { return !a; }
/* What a callee leaves above a narrow result is not its caller's to read. */
uint64_t dirty_result(void) { return 0xFFFFFFFFFFFFFF00u; }
/* A caller widens a narrow argument: read whole here. */
int64_t widened(int8_t a, uint8_t b, int16_t c, uint16_t d) { return (int64_t)a + b + c + d; }
int64_t many(int8_t a, double b, int64_t c, float d, uint8_t e, int32_t f, int16_t g, uint16_t h, int64_t i, uint8_t j,
    int16_t k, int8_t l, double m, double n, double o, double p, double q, double r, double s, float t, double u) {
    return a + (int64_t)b * 2 + c * 3 + (int64_t)d * 5 + e * 7 + f * 11 + g * 13 + h * 17 + i * 19 + j * 23 + k * 29 + l * 31 +
        (int64_t)(m + n * 2 + o * 3 + p * 4 + q * 5 + r * 6 + s * 7 + t * 8 + u * 9);
}

int64_t sum_i32(const int32_t *items, size_t count) { int64_t s = 0; for (size_t i = 0; i < count; i++) s += items[i]; return s; }
double sum_f32(const float *items, uint32_t count) { double s = 0; for (uint32_t i = 0; i < count; i++) s += items[i]; return s; }
void double_i16(int16_t *items, size_t count) { for (size_t i = 0; i < count; i++) items[i] = (int16_t)(items[i] * 2); }
void flip(bool *items, size_t count) { for (size_t i = 0; i < count; i++) items[i] = !items[i]; }
void fill(uint8_t *items, uint8_t with, size_t count) { memset(items, with, count); }
int32_t short_count(const uint8_t *items, uint8_t count) { return items == NULL ? -1 : count; }
void big_list(uint64_t *items, size_t count) { for (size_t i = 0; i < count; i++) items[i] = UINT64_MAX; }

void swap_i32(int32_t *a, int32_t *b) { int32_t c = *a; *a = *b; *b = c; }
void set_all(bool *a, uint8_t *b, float *c, double *d, int64_t *e) { *a = !*a; *b += 1; *c *= 2; *d *= 2; *e -= 1; }
void big_u64(uint64_t *a) { *a = UINT64_MAX; }
uint64_t give_u64(void) { return UINT64_MAX; }

static int32_t box;
void *open_box(int32_t value) { box = value; return value == 0 ? NULL : &box; }
int32_t read_box(void *at) { return at == NULL ? -1 : *(int32_t *)at; }
int32_t make_box(void **at, int32_t value) { *at = open_box(value); return at != NULL; }

const char *name_of(int32_t which) { return which == 0 ? NULL : which == 1 ? "h\xc3\xa9llo" : "bad \xff byte"; }
int32_t text_size(const char *text) { return text == NULL ? -1 : (int32_t)strlen(text); }
static int32_t alive;
char *new_text(int32_t size) {
    if (size < 0) return NULL;
    char *text = malloc((size_t)size + 1);
    memset(text, 'x', (size_t)size);
    text[size] = 0;
    alive++;
    return text;
}
void free_text(void *text) { alive--; free(text); }
int32_t texts_alive(void) { return alive; }

typedef struct { int32_t x, y; } Small;
typedef struct { double x, y, z; } Vector;
typedef struct { int8_t a; double b; uint16_t c; bool d; float e; } Mixed;
Small turn(Small s) { Small r = { s.y, s.x }; return r; }
Vector scale(Vector v, double by) { Vector r = { v.x * by, v.y * by, v.z * by }; return r; }
Mixed mix(int32_t before, Mixed m, int32_t after) {
    Mixed r = { (int8_t)(m.a - 1), m.b + before, (uint16_t)(m.c + after), !m.d, m.e * 2 };
    return r;
}

int32_t fail_with(int32_t code) { errno = code; return -1; }
int32_t *my_errno(void) { return &errno; }
int32_t int_at(int32_t *at) { return *at; }

/* The system's own numbers, by name; -1 for one that is not here. */
int64_t constant(const char *name) {
    if (strcmp(name, "O_RDWR|O_CREAT|O_EXCL") == 0) return O_RDWR | O_CREAT | O_EXCL;
    if (strcmp(name, "O_NONBLOCK") == 0) return O_NONBLOCK;
    if (strcmp(name, "F_GETFL") == 0) return F_GETFL;
    if (strcmp(name, "F_SETFL") == 0) return F_SETFL;
    if (strcmp(name, "FIONREAD") == 0) return FIONREAD;
    if (strcmp(name, "TIOCGWINSZ") == 0) return TIOCGWINSZ;
    if (strcmp(name, "ENOENT") == 0) return ENOENT;
    if (strcmp(name, "EBADF") == 0) return EBADF;
    return -1;
}
int32_t permissions(const char *path) {
    struct stat found;
    return stat(path, &found) == 0 ? (int32_t)(found.st_mode & 0777) : -1;
}
