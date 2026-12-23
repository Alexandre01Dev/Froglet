#include "past.h"
#include <string.h>
struct Pond { int depth; };
static struct Pond two[2];
/* frog sees at[2] = 3, and leaves the function out: what memcpy writes it does not see. */
void position(double *at) { double all[3] = { 1, 2, 3 }; memcpy(at, all, sizeof all); }
void bounds(Point *box) { Point all[2] = { { 0, 0 }, { 1, 1 } }; memcpy(box, all, sizeof all); }
void name_of(char *out) { strcpy(out, "a very long name for a colour"); }
void identity(double *m, int n) { for (int i = 0; i < n * n; i++) m[i] = i % (n + 1) == 0; }
void ponds(Pond **pond) { pond[0] = &two[0]; pond[1] = &two[1]; }
void quiet(double *at) { *at = 4; }
